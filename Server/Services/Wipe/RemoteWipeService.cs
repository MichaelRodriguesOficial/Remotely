using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using System.Text.Json;

namespace Monitaris.Server.Services.Wipe;

public interface IRemoteWipeService
{
    /// <summary>Registra o pedido. Vai na hora se o computador estiver online; senão, quando conectar.</summary>
    Task<Result<RemoteWipeJob>> Request(MonitarisUser user, Device device, RemoteWipeRequest request);

    /// <summary>Cancela um pedido que ainda não foi enviado.</summary>
    Task<Result> Cancel(MonitarisUser user, string jobId);

    Task<List<RemoteWipeJob>> GetJobs(string organizationId, string deviceId);

    /// <summary>Envia os pedidos pendentes dos computadores online (o worker chama a cada minuto).</summary>
    Task<int> Dispatch(CancellationToken cancellationToken = default);
}

public class RemoteWipeService : IRemoteWipeService
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan AgentTimeout = TimeSpan.FromMinutes(30);

    private readonly IAppDbFactory _dbFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly ILogger<RemoteWipeService> _logger;
    private readonly SemaphoreSlim _dispatchLock = new(1, 1);

    public RemoteWipeService(
        IAppDbFactory dbFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        ILogger<RemoteWipeService> logger)
    {
        _dbFactory = dbFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _logger = logger;
    }

    public async Task<Result<RemoteWipeJob>> Request(MonitarisUser user, Device device, RemoteWipeRequest request)
    {
        if (!user.IsAdministrator)
        {
            return Result.Fail<RemoteWipeJob>("Só administradores da organização apagam dados.");
        }
        if (device.OrganizationID != user.OrganizationID)
        {
            return Result.Fail<RemoteWipeJob>("Computador não encontrado.");
        }

        request.Paths = request.Paths.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var isWindows = device.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) == true;
        if (WipeRules.Validate(request, isWindows) is { } error)
        {
            return Result.Fail<RemoteWipeJob>(error);
        }

        using var db = _dbFactory.GetContext();
        var open = (await db.RemoteWipeJobs.AsNoTracking().Where(x => x.DeviceID == device.ID).Select(x => x.Status).ToListAsync())
            .Any(WipeStatuses.IsOpen);
        if (open)
        {
            return Result.Fail<RemoteWipeJob>("Já há um pedido em aberto para este computador. Cancele ou espere terminar.");
        }

        var job = new RemoteWipeJob
        {
            OrganizationID = device.OrganizationID,
            DeviceID = device.ID,
            DeviceName = device.DeviceName,
            Mode = request.Mode,
            Description = Truncate(WipeRules.Describe(request), 500),
            Status = WipeStatuses.Pending,
            RequestedBy = user.UserName ?? string.Empty,
            RequestedAt = DateTimeOffset.Now
        };
        request.RequestId = job.ID;
        job.Request = JsonSerializer.Serialize(request, _json);
        db.RemoteWipeJobs.Add(job);
        await db.SaveChangesAsync();

        _logger.LogWarning("Remote wipe {job} ({mode}) of {device} requested by {user}: {description}",
            job.ID, job.Mode, device.DeviceName, user.UserName, job.Description);

        _ = Task.Run(() => Dispatch());
        return Result.Ok(job);
    }

    public async Task<Result> Cancel(MonitarisUser user, string jobId)
    {
        if (!user.IsAdministrator)
        {
            return Result.Fail("Só administradores cancelam.");
        }
        using var db = _dbFactory.GetContext();
        var job = await db.RemoteWipeJobs.FirstOrDefaultAsync(x => x.ID == jobId && x.OrganizationID == user.OrganizationID);
        if (job is null)
        {
            return Result.Fail("Pedido não encontrado.");
        }
        if (job.Status != WipeStatuses.Pending)
        {
            return Result.Fail("O pedido já foi enviado ao computador e não dá mais para cancelar.");
        }
        job.Status = WipeStatuses.Canceled;
        job.CompletedAt = DateTimeOffset.Now;
        job.CanceledBy = user.UserName;
        await db.SaveChangesAsync();
        _logger.LogWarning("Remote wipe {job} canceled by {user}.", job.ID, user.UserName);
        return Result.Ok();
    }

    public async Task<List<RemoteWipeJob>> GetJobs(string organizationId, string deviceId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.RemoteWipeJobs.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId && x.DeviceID == deviceId)
                .ToListAsync())
            .OrderByDescending(x => x.RequestedAt)
            .ToList();
    }

    public async Task<int> Dispatch(CancellationToken cancellationToken = default)
    {
        if (!await _dispatchLock.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken))
        {
            return 0;
        }
        try
        {
            List<RemoteWipeJob> pending;
            using (var db = _dbFactory.GetContext())
            {
                pending = await db.RemoteWipeJobs.Where(x => x.Status == WipeStatuses.Pending).ToListAsync(cancellationToken);
            }

            var sent = 0;
            foreach (var job in pending)
            {
                if (!_sessionCache.TryGetByDeviceId(job.DeviceID, out var device) ||
                    device.OrganizationID != job.OrganizationID ||
                    !_sessionCache.HasCapability(job.DeviceID, AgentCapabilities.Wipe) ||
                    !_sessionCache.TryGetConnectionId(job.DeviceID, out var connectionId))
                {
                    continue;
                }

                var request = JsonSerializer.Deserialize<RemoteWipeRequest>(job.Request, _json) ?? new RemoteWipeRequest();
                await Update(job.ID, x => { x.Status = WipeStatuses.Sent; x.SentAt = DateTimeOffset.Now; });
                sent++;

                RemoteWipeResult result;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(AgentTimeout);
                    result = await _agentHub.Clients.Client(connectionId).WipeDevice(request, timeout.Token);
                }
                catch (Exception ex)
                {
                    // Restaurar de fábrica pode derrubar a conexão antes da resposta.
                    result = new RemoteWipeResult
                    {
                        Message = request.Mode == WipeModes.FactoryReset
                            ? "O computador desconectou antes de responder (esperado se a restauração começou): " + ex.Message
                            : "O agente não respondeu: " + ex.Message
                    };
                }

                var text = result.Message + (result.Details.Count > 0 ? "\n" + string.Join("\n", result.Details) : string.Empty);
                await Update(job.ID, x =>
                {
                    x.Status = result.Success ? WipeStatuses.Done : WipeStatuses.Failed;
                    x.CompletedAt = DateTimeOffset.Now;
                    x.Result = Truncate(text, 4000);
                });
                _logger.LogWarning("Remote wipe {job} of {device} finished. Success: {success}. {message}",
                    job.ID, job.DeviceName, result.Success, result.Message);
            }
            return sent;
        }
        finally
        {
            _dispatchLock.Release();
        }
    }

    /// <summary>Pedidos "enviados" sem resposta há muito tempo (o servidor reiniciou no meio): marca como falha.</summary>
    public async Task ExpireStale(CancellationToken cancellationToken)
    {
        using var db = _dbFactory.GetContext();
        var limit = DateTimeOffset.Now - AgentTimeout - TimeSpan.FromMinutes(10);
        var stale = (await db.RemoteWipeJobs.Where(x => x.Status == WipeStatuses.Sent).ToListAsync(cancellationToken))
            .Where(x => x.SentAt < limit)
            .ToList();
        foreach (var job in stale)
        {
            job.Status = WipeStatuses.Failed;
            job.CompletedAt = DateTimeOffset.Now;
            job.Result = "Sem resposta do computador. Confira na aba Arquivos se os dados foram apagados.";
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task Update(string jobId, Action<RemoteWipeJob> change)
    {
        using var db = _dbFactory.GetContext();
        var job = await db.RemoteWipeJobs.FirstAsync(x => x.ID == jobId);
        change(job);
        await db.SaveChangesAsync();
    }

    private static string Truncate(string text, int max) => text.Length > max ? text[..max] : text;
}

/// <summary>Envia os pedidos de apagar dados quando o computador fica online.</summary>
public class RemoteWipeWorker : BackgroundService
{
    private readonly IRemoteWipeService _wipe;
    private readonly ILogger<RemoteWipeWorker> _logger;

    public RemoteWipeWorker(IRemoteWipeService wipe, ILogger<RemoteWipeWorker> logger)
    {
        _wipe = wipe;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            if (_wipe is RemoteWipeService service)
            {
                await service.ExpireStale(stoppingToken);
            }
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                try
                {
                    await _wipe.Dispatch(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Error while dispatching remote wipes.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}
