using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Server.Hubs;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Protocol;

namespace Remotely.Server.Services.Terms;

/// <summary>Situação do termo em um computador, para a tela.</summary>
public sealed record DeviceTermsRow(Device Device, DeviceTermsState? State, bool UpToDate, int Accepted);

public interface ITermsService
{
    Task<TermsOfUse> Get(string organizationId);

    /// <summary>Salva e, se mudou, sobe a versão e envia aos computadores online.</summary>
    Task<Result<TermsOfUse>> Save(string organizationId, bool enabled, string title, string text, string userName);

    Task<List<TermsAcceptance>> GetAcceptances(string organizationId, int take = 2000);
    Task<Dictionary<string, DeviceTermsState>> GetStates(string organizationId);

    /// <summary>Guarda as entradas informadas pelo agente. Verdadeiro = pode tirar da fila.</summary>
    Task<bool> RecordLogons(Device device, IReadOnlyCollection<TermsLogon> logons);

    /// <summary>Envia o termo aos computadores online que estão com outra versão.</summary>
    Task<int> PushPending(CancellationToken cancellationToken = default);
}

public class TermsService : ITermsService
{
    private readonly IAppDbFactory _dbFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly ILogger<TermsService> _logger;

    public TermsService(
        IAppDbFactory dbFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        ILogger<TermsService> logger)
    {
        _dbFactory = dbFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _logger = logger;
    }

    public async Task<TermsOfUse> Get(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return await db.TermsOfUse.AsNoTracking().FirstOrDefaultAsync(x => x.OrganizationID == organizationId)
            ?? new TermsOfUse { OrganizationID = organizationId };
    }

    public async Task<Result<TermsOfUse>> Save(string organizationId, bool enabled, string title, string text, string userName)
    {
        title = (title ?? string.Empty).Trim();
        text = TermsRules.NormalizeText(text);
        if (TermsRules.Validate(enabled, title, text) is { } error)
        {
            return Result.Fail<TermsOfUse>(error);
        }

        using var db = _dbFactory.GetContext();
        var terms = await db.TermsOfUse.FirstOrDefaultAsync(x => x.OrganizationID == organizationId);
        if (terms is null)
        {
            terms = new TermsOfUse { OrganizationID = organizationId };
            db.TermsOfUse.Add(terms);
        }
        var changed = terms.Version == 0 || terms.Enabled != enabled || terms.Title != title || terms.Text != text;
        if (!changed)
        {
            return Result.Ok(terms);
        }
        terms.Enabled = enabled;
        terms.Title = title;
        terms.Text = text;
        terms.Version++;
        terms.UpdatedAt = DateTimeOffset.Now;
        terms.UpdatedBy = userName;
        await db.SaveChangesAsync();
        _logger.LogInformation("Terms of use v{version} of {org} saved by {user} (enabled: {enabled}).", terms.Version, organizationId, userName, enabled);

        _ = Task.Run(() => PushPending());
        return Result.Ok(terms);
    }

    public async Task<List<TermsAcceptance>> GetAcceptances(string organizationId, int take = 2000)
    {
        using var db = _dbFactory.GetContext();
        return (await db.TermsAcceptances.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId)
                .ToListAsync())
            .OrderByDescending(x => x.AcceptedAt)
            .Take(take)
            .ToList();
    }

    public async Task<Dictionary<string, DeviceTermsState>> GetStates(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return await db.DeviceTermsStates.AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .ToDictionaryAsync(x => x.DeviceID);
    }

    public async Task<bool> RecordLogons(Device device, IReadOnlyCollection<TermsLogon> logons)
    {
        if (logons is null || logons.Count == 0)
        {
            return true;
        }
        using var db = _dbFactory.GetContext();
        var terms = await db.TermsOfUse.AsNoTracking().FirstOrDefaultAsync(x => x.OrganizationID == device.OrganizationID);
        if (terms is null)
        {
            return true;
        }

        var existing = (await db.TermsAcceptances.AsNoTracking()
                .Where(x => x.DeviceID == device.ID)
                .Select(x => new { x.UserName, x.Version })
                .ToListAsync())
            .Select(x => (x.UserName.ToLowerInvariant(), x.Version))
            .ToHashSet();

        foreach (var logon in logons.Take(200))
        {
            var user = (logon.UserName ?? string.Empty).Trim();
            // Só versões que de fato existiram nesta organização, e uma vez por usuário/versão/computador.
            if (user.Length == 0 || user.Length > 256 || logon.Version <= 0 || logon.Version > terms.Version ||
                !existing.Add((user.ToLowerInvariant(), logon.Version)))
            {
                continue;
            }
            db.TermsAcceptances.Add(new TermsAcceptance
            {
                OrganizationID = device.OrganizationID,
                DeviceID = device.ID,
                DeviceName = device.DeviceName,
                UserName = user,
                Version = logon.Version,
                AcceptedAt = logon.SeenAt > DateTimeOffset.Now.AddMinutes(5) ? DateTimeOffset.Now : logon.SeenAt
            });
        }
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<int> PushPending(CancellationToken cancellationToken = default)
    {
        Dictionary<string, TermsOfUse> terms;
        Dictionary<string, DeviceTermsState> states;
        using (var db = _dbFactory.GetContext())
        {
            terms = await db.TermsOfUse.AsNoTracking().Where(x => x.Version > 0).ToDictionaryAsync(x => x.OrganizationID, cancellationToken);
            states = await db.DeviceTermsStates.AsNoTracking().ToDictionaryAsync(x => x.DeviceID, cancellationToken);
        }
        if (terms.Count == 0)
        {
            return 0;
        }

        var sent = 0;
        foreach (var device in _sessionCache.GetAllDevices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!terms.TryGetValue(device.OrganizationID, out var current) ||
                device.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) != true ||
                !_sessionCache.HasCapability(device.ID, AgentCapabilities.Terms) ||
                !_sessionCache.TryGetConnectionId(device.ID, out var connectionId))
            {
                continue;
            }
            if (states.TryGetValue(device.ID, out var state) && state.Version == current.Version && state.Success)
            {
                continue;
            }
            // Nunca ligado neste computador e o termo está desligado: nada a tirar.
            if (state is null && !current.Enabled)
            {
                continue;
            }

            DeviceCommandResult result;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                result = await _agentHub.Clients.Client(connectionId).ApplyTerms(new TermsNotice
                {
                    Version = current.Version,
                    Enabled = current.Enabled,
                    Title = current.Title,
                    Text = current.Text
                }, timeout.Token);
            }
            catch (Exception ex)
            {
                result = DeviceCommandResult.Fail("O agente não respondeu: " + ex.Message);
            }

            await SaveState(device, current.Version, result);
            sent++;
        }
        return sent;
    }

    private async Task SaveState(Device device, int version, DeviceCommandResult result)
    {
        using var db = _dbFactory.GetContext();
        var state = await db.DeviceTermsStates.FirstOrDefaultAsync(x => x.DeviceID == device.ID);
        if (state is null)
        {
            state = new DeviceTermsState { DeviceID = device.ID };
            db.DeviceTermsStates.Add(state);
        }
        state.OrganizationID = device.OrganizationID;
        state.Version = version;
        state.Success = result.Success;
        state.AppliedAt = DateTimeOffset.Now;
        var message = result.Message ?? string.Empty;
        state.Message = message.Length > 500 ? message[..500] : message;
        await db.SaveChangesAsync();
    }
}

/// <summary>Leva o termo aos computadores que conectaram depois da mudança (a cada 5 minutos).</summary>
public class TermsWorker : BackgroundService
{
    private readonly ITermsService _terms;
    private readonly ILogger<TermsWorker> _logger;

    public TermsWorker(ITermsService terms, ILogger<TermsWorker> logger)
    {
        _terms = terms;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            do
            {
                try
                {
                    await _terms.PushPending(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Error while sending the terms of use.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}
