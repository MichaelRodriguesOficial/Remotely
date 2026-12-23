using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using System.Text.Json;

namespace Monitaris.Server.Services.Compliance;

public interface IComplianceService
{
    Task<Dictionary<string, DeviceComplianceRecord>> GetRecords(string organizationId);
    Task<DeviceComplianceReport?> GetReport(string organizationId, string deviceId);
    Task<List<BitLockerKey>> GetKeys(string organizationId, string deviceId);

    /// <summary>Pede o relatório ao agente agora e grava (e guarda as chaves do BitLocker, se ligado).</summary>
    Task<Result<DeviceComplianceReport>> Collect(string organizationId, string deviceId, CancellationToken cancellationToken = default);

    /// <summary>Senha de recuperação em texto (só administradores; fica no log).</summary>
    Task<Result<string>> RevealKey(string organizationId, string keyId, string userName);

    /// <summary>Coleta dos computadores online sem relatório recente (o ComplianceWorker chama).</summary>
    Task CollectStale(CancellationToken cancellationToken);
}

public class ComplianceService : IComplianceService
{
    private static readonly TimeSpan Freshness = TimeSpan.FromHours(6);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly IAppDbFactory _dbFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDataProtector _protector;
    private readonly ILogger<ComplianceService> _logger;

    public ComplianceService(
        IAppDbFactory dbFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IServiceScopeFactory scopeFactory,
        IDataProtectionProvider dataProtection,
        ILogger<ComplianceService> logger)
    {
        _dbFactory = dbFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _scopeFactory = scopeFactory;
        _protector = dataProtection.CreateProtector("Remotely.BitLockerRecoveryKeys.v1");
        _logger = logger;
    }

    public async Task<Dictionary<string, DeviceComplianceRecord>> GetRecords(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return await db.DeviceCompliance.AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .ToDictionaryAsync(x => x.DeviceID);
    }

    public async Task<DeviceComplianceReport?> GetReport(string organizationId, string deviceId)
    {
        using var db = _dbFactory.GetContext();
        var record = await db.DeviceCompliance.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.DeviceID == deviceId);
        return record is null ? null : Read(record.Report);
    }

    public async Task<List<BitLockerKey>> GetKeys(string organizationId, string deviceId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.BitLockerKeys.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId && x.DeviceID == deviceId)
                .ToListAsync())
            .OrderBy(x => x.Drive)
            .ThenByDescending(x => x.LastSeenAt)
            .ToList();
    }

    public async Task<Result<DeviceComplianceReport>> Collect(string organizationId, string deviceId, CancellationToken cancellationToken = default)
    {
        if (!_sessionCache.TryGetByDeviceId(deviceId, out var device) || device.OrganizationID != organizationId ||
            !_sessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            return Result.Fail<DeviceComplianceReport>("O computador está offline. Mostrando o último relatório.");
        }
        if (!_sessionCache.HasCapability(deviceId, AgentCapabilities.Compliance))
        {
            return Result.Fail<DeviceComplianceReport>("Este agente é de uma versão antiga. Use \"Atualizar agente\" e tente de novo.");
        }

        var escrow = await EscrowEnabled();
        DeviceComplianceReport report;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            report = await _agentHub.Clients.Client(connectionId).GetCompliance(escrow, timeout.Token);
        }
        catch (Exception ex)
        {
            return Result.Fail<DeviceComplianceReport>("O agente não respondeu: " + ex.Message);
        }

        await Save(device, report, escrow);
        return Result.Ok(report);
    }

    public async Task<Result<string>> RevealKey(string organizationId, string keyId, string userName)
    {
        using var db = _dbFactory.GetContext();
        var key = await db.BitLockerKeys.AsNoTracking().FirstOrDefaultAsync(x => x.ID == keyId && x.OrganizationID == organizationId);
        if (key is null)
        {
            return Result.Fail<string>("Chave não encontrada.");
        }
        try
        {
            var password = _protector.Unprotect(key.ProtectedPassword);
            _logger.LogWarning("BitLocker recovery key {keyId} of device {deviceId} ({drive}) revealed by {user}.",
                key.KeyId, key.DeviceID, key.Drive, userName);
            return Result.Ok(password);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not unprotect BitLocker key {keyId}.", key.ID);
            return Result.Fail<string>("Não foi possível abrir a chave (as chaves de proteção do servidor mudaram?).");
        }
    }

    public async Task CollectStale(CancellationToken cancellationToken)
    {
        var records = new Dictionary<string, DateTimeOffset>();
        using (var db = _dbFactory.GetContext())
        {
            foreach (var item in await db.DeviceCompliance.AsNoTracking().Select(x => new { x.DeviceID, x.CollectedAt }).ToListAsync(cancellationToken))
            {
                records[item.DeviceID] = item.CollectedAt;
            }
        }

        foreach (var device in _sessionCache.GetAllDevices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (records.TryGetValue(device.ID, out var collected) && DateTimeOffset.Now - collected < Freshness)
            {
                continue;
            }
            if (!_sessionCache.HasCapability(device.ID, AgentCapabilities.Compliance))
            {
                continue;
            }
            var result = await Collect(device.OrganizationID, device.ID, cancellationToken);
            if (!result.IsSuccess)
            {
                _logger.LogDebug("Compliance of {device} not collected: {reason}", device.DeviceName, result.Reason);
            }
            // Espalha a coleta para não pesar no servidor.
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }

    private async Task Save(Device device, DeviceComplianceReport report, bool escrow)
    {
        var now = DateTimeOffset.Now;
        using var db = _dbFactory.GetContext();

        if (escrow)
        {
            var existing = await db.BitLockerKeys.Where(x => x.DeviceID == device.ID).ToListAsync();
            foreach (var volume in report.Volumes)
            {
                foreach (var key in volume.RecoveryKeys.Where(x => ComplianceRules.IsRecoveryPassword(x.Password)))
                {
                    var saved = existing.FirstOrDefault(x => x.KeyId == key.KeyId && x.Drive == volume.Drive);
                    if (saved is null)
                    {
                        db.BitLockerKeys.Add(new BitLockerKey
                        {
                            OrganizationID = device.OrganizationID,
                            DeviceID = device.ID,
                            Drive = volume.Drive,
                            KeyId = key.KeyId,
                            ProtectedPassword = _protector.Protect(key.Password!),
                            CollectedAt = now,
                            LastSeenAt = now
                        });
                        _logger.LogInformation("BitLocker recovery key {keyId} of {device} ({drive}) stored.", key.KeyId, device.DeviceName, volume.Drive);
                    }
                    else
                    {
                        saved.LastSeenAt = now;
                        saved.ProtectedPassword = _protector.Protect(key.Password!);
                    }
                }
            }
        }

        // O relatório guardado nunca leva as senhas.
        foreach (var key in report.Volumes.SelectMany(x => x.RecoveryKeys))
        {
            key.Password = null;
        }

        var record = await db.DeviceCompliance.FirstOrDefaultAsync(x => x.DeviceID == device.ID);
        if (record is null)
        {
            record = new DeviceComplianceRecord { DeviceID = device.ID };
            db.DeviceCompliance.Add(record);
        }
        record.OrganizationID = device.OrganizationID;
        record.CollectedAt = report.CollectedAt == default ? now : report.CollectedAt;
        record.Score = report.Score;
        record.Overall = report.Overall;
        record.Report = JsonSerializer.Serialize(report, _json);
        await db.SaveChangesAsync();
    }

    private async Task<bool> EscrowEnabled()
    {
        using var scope = _scopeFactory.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IDataService>().GetSettings()).EscrowBitLockerKeys;
    }

    public static DeviceComplianceReport? Read(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<DeviceComplianceReport>(json ?? "{}", _json);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Atualiza a conformidade dos computadores online a cada poucas horas.</summary>
public class ComplianceWorker : BackgroundService
{
    private readonly IComplianceService _compliance;
    private readonly ILogger<ComplianceWorker> _logger;

    public ComplianceWorker(IComplianceService compliance, ILogger<ComplianceWorker> logger)
    {
        _compliance = compliance;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                await _compliance.CollectStale(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while collecting compliance.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
