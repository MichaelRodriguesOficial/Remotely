using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models.Deploy;
using Monitaris.Shared.Protocol;
using System.Threading.Channels;

namespace Monitaris.Server.Services.Deploy;

public interface IDeployDispatcher
{
    /// <summary>Roda uma rodada agora (nova distribuição, computador que conectou, nova tentativa).</summary>
    void Kick();

    /// <summary>Pede ao agente para interromper o pacote em execução.</summary>
    Task CancelOnAgent(string deviceId, string targetId);
}

/// <summary>
/// Envia os pacotes aos computadores: a cada minuto (ou na hora, com <see cref="Kick"/>) olha as
/// distribuições ativas, inclui novos membros dos grupos, respeita janela de horário e tentativas,
/// reaplica quando pedido e marca como perdida a execução que não respondeu.
/// </summary>
public class DeployDispatcher : BackgroundService, IDeployDispatcher
{
    /// <summary>Máximo de envios por distribuição a cada rodada, para não derrubar a rede.</summary>
    private const int MaxSendsPerJobPerTick = 50;

    private readonly Channel<bool> _kicks = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly IAppDbFactory _dbFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly IExpiringTokenService _tokens;
    private readonly IDeployService _deployService;
    private readonly IServiceScopeFactory _scopeFactory;
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;
    private readonly ILogger<DeployDispatcher> _logger;

    public DeployDispatcher(
        IAppDbFactory dbFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IExpiringTokenService tokens,
        IDeployService deployService,
        ILogger<DeployDispatcher> logger,
        IServiceScopeFactory? scopeFactory = null)
    {
        _scopeFactory = scopeFactory!;
        _deployService = deployService;
        _dbFactory = dbFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _tokens = tokens;
        _logger = logger;
    }

    public void Kick() => _kicks.Writer.TryWrite(true);

    public async Task CancelOnAgent(string deviceId, string targetId)
    {
        if (_sessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            try
            {
                await _agentHub.Clients.Client(connectionId).CancelDeployment(targetId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not cancel deployment {targetId} on {deviceId}.", targetId, deviceId);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Agendamentos de script antigos viram implantações repetidas (motor único).
        try
        {
            using var scope = _scopeFactory.CreateScope();
            await _deployService.MigrateLegacySchedules(scope.ServiceProvider.GetRequiredService<IDataService>());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while migrating script schedules.");
        }

        try
        {
            // Dá tempo dos agentes reconectarem depois que o servidor sobe.
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnce(DateTimeOffset.Now);
                if (DateTimeOffset.Now - _lastCleanup > TimeSpan.FromHours(6))
                {
                    _lastCleanup = DateTimeOffset.Now;
                    await _deployService.CleanupOrphanFiles();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while dispatching deployments.");
            }

            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wait.CancelAfter(TimeSpan.FromMinutes(1));
                await _kicks.Reader.ReadAsync(wait.Token);
                // Junta vários pedidos seguidos numa rodada só.
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // Passou o minuto: rodada normal.
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async Task<int> RunOnce(DateTimeOffset now)
    {
        using var db = _dbFactory.GetContext();
        var jobs = await db.DeployJobs
            .Where(x => x.Status == DeployJobStatuses.Active)
            .ToListAsync();

        var sent = 0;
        foreach (var job in jobs)
        {
            if (job.StartAt > now)
            {
                continue;
            }

            if (job.EndAt is not null && job.EndAt < now)
            {
                await Finish(db, job, now);
                continue;
            }

            await Repeat(db, job, now);
            await DeployService.ExpandTargets(db, job);
            await Watchdog(db, job, now);
            await Reapply(db, job, now);

            if (!DeployRules.IsInWindow(now.ToLocalTime().TimeOfDay, job.WindowStart, job.WindowEnd))
            {
                continue;
            }

            sent += await SendDue(db, job, now);
            await FinishIfDone(db, job);
        }
        return sent;
    }

    /// <summary>
    /// Só computadores fixos, sem reaplicação e todos com resultado final: a distribuição termina.
    /// Com grupos (alguém pode entrar depois) ou reaplicação, continua ativa.
    /// </summary>
    private static async Task FinishIfDone(AppDb db, DeployJob job)
    {
        if (job.ReapplyHours > 0 || job.RepeatInterval is not null || DeployService.ReadTargets(job.Targets).GroupIds.Count > 0)
        {
            return;
        }

        var open = await db.DeployJobTargets.AnyAsync(x => x.JobID == job.ID &&
            (x.Status == DeployTargetStatuses.Pending || x.Status == DeployTargetStatuses.Retrying ||
             x.Status == DeployTargetStatuses.Sent || x.Status == DeployTargetStatuses.Downloading ||
             x.Status == DeployTargetStatuses.Checking || x.Status == DeployTargetStatuses.Running));
        if (!open && await db.DeployJobTargets.AnyAsync(x => x.JobID == job.ID))
        {
            job.Status = DeployJobStatuses.Finished;
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Hora da repetição: todos os computadores rodam de novo.</summary>
    private static async Task Repeat(AppDb db, DeployJob job, DateTimeOffset now)
    {
        if (job.RepeatInterval is null || job.NextRunAt is null || job.NextRunAt > now)
        {
            return;
        }

        var targets = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID &&
                (x.Status == DeployTargetStatuses.Succeeded || x.Status == DeployTargetStatuses.Skipped ||
                 x.Status == DeployTargetStatuses.Failed || x.Status == DeployTargetStatuses.Expired ||
                 x.Status == DeployTargetStatuses.Retrying))
            .ToListAsync();
        foreach (var target in targets)
        {
            target.Status = DeployTargetStatuses.Pending;
            target.Attempts = 0;
            target.NextAttemptAt = null;
            target.FinishedAt = null;
            target.Message = "Repetição agendada.";
        }

        job.NextRunAt = DeployRepeat.Next(job.NextRunAt.Value, job.RepeatInterval, now);
        await db.SaveChangesAsync();
    }

    private static async Task Finish(AppDb db, DeployJob job, DateTimeOffset now)
    {
        var waiting = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID && (x.Status == DeployTargetStatuses.Pending || x.Status == DeployTargetStatuses.Retrying))
            .ToListAsync();
        foreach (var target in waiting)
        {
            target.Status = target.Status == DeployTargetStatuses.Retrying ? DeployTargetStatuses.Failed : DeployTargetStatuses.Expired;
            target.Message = target.Status == DeployTargetStatuses.Failed
                ? $"{target.Message} (a distribuição terminou antes da nova tentativa)"
                : "A distribuição terminou sem o computador ficar online.";
            target.FinishedAt = now;
            target.NextAttemptAt = null;
        }
        job.Status = DeployJobStatuses.Finished;
        await db.SaveChangesAsync();
    }

    /// <summary>Execução sem resposta além do tempo das ações: conta como falha (e tenta de novo, se puder).</summary>
    private static async Task Watchdog(AppDb db, DeployJob job, DateTimeOffset now)
    {
        var running = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID &&
                (x.Status == DeployTargetStatuses.Sent || x.Status == DeployTargetStatuses.Downloading ||
                 x.Status == DeployTargetStatuses.Checking || x.Status == DeployTargetStatuses.Running))
            .ToListAsync();
        if (running.Count == 0)
        {
            return;
        }

        var timeout = DeployLimits.RunTimeout(DeployService.ReadDefinition(job.Definition).GetPhase(job.Operation));
        var changed = false;
        foreach (var target in running.Where(x => x.LastAttemptAt is null || x.LastAttemptAt + timeout < now))
        {
            changed = true;
            if (target.Attempts < job.MaxAttempts)
            {
                target.Status = DeployTargetStatuses.Retrying;
                target.NextAttemptAt = now.AddMinutes(job.RetryMinutes);
                target.Message = "O computador não respondeu a tempo; nova tentativa agendada.";
            }
            else
            {
                target.Status = DeployTargetStatuses.Failed;
                target.FinishedAt = now;
                target.Message = "O computador não respondeu a tempo.";
            }
        }
        if (changed)
        {
            await db.SaveChangesAsync();
        }
    }

    private static async Task Reapply(AppDb db, DeployJob job, DateTimeOffset now)
    {
        if (job.ReapplyHours <= 0)
        {
            return;
        }

        var due = now.AddHours(-job.ReapplyHours);
        var targets = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID &&
                (x.Status == DeployTargetStatuses.Succeeded || x.Status == DeployTargetStatuses.Skipped))
            .ToListAsync();
        var changed = false;
        foreach (var target in targets.Where(x => x.FinishedAt is not null && x.FinishedAt < due))
        {
            target.Status = DeployTargetStatuses.Pending;
            target.Attempts = 0;
            target.Message = "Reaplicação agendada.";
            changed = true;
        }
        if (changed)
        {
            await db.SaveChangesAsync();
        }
    }

    private async Task<int> SendDue(AppDb db, DeployJob job, DateTimeOffset now)
    {
        var candidates = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID &&
                (x.Status == DeployTargetStatuses.Pending || x.Status == DeployTargetStatuses.Retrying))
            .ToListAsync();

        var due = candidates
            .Where(x => x.Status == DeployTargetStatuses.Pending || x.NextAttemptAt is null || x.NextAttemptAt <= now)
            .Where(x => _sessionCache.TryGetConnectionId(x.DeviceID, out _))
            .OrderBy(x => x.Attempts)
            .ThenBy(x => x.CreatedAt)
            .Take(MaxSendsPerJobPerTick)
            .ToList();
        if (due.Count == 0)
        {
            return 0;
        }

        var definition = DeployService.ReadDefinition(job.Definition);
        var phase = definition.GetPhase(job.Operation);
        var timeout = DeployLimits.RunTimeout(phase);
        var sent = 0;

        foreach (var target in due)
        {
            if (!_sessionCache.HasCapability(target.DeviceID, AgentCapabilities.Deploy))
            {
                if (target.Message != OldAgentMessage)
                {
                    target.Message = OldAgentMessage;
                    await db.SaveChangesAsync();
                }
                continue;
            }
            if (!_sessionCache.TryGetConnectionId(target.DeviceID, out var connectionId))
            {
                continue;
            }

            target.Status = DeployTargetStatuses.Sent;
            target.Attempts++;
            target.LastAttemptAt = now;
            target.NextAttemptAt = null;
            target.FinishedAt = null;
            target.Message = target.Attempts > 1 ? $"Enviado (tentativa {target.Attempts} de {job.MaxAttempts})." : "Enviado ao computador.";
            await db.SaveChangesAsync();

            var instruction = new DeployInstruction
            {
                TargetId = target.ID,
                JobName = job.Name,
                PackageName = job.PackageName,
                PackageVersion = job.PackageVersion,
                Operation = job.Operation,
                Kind = job.Kind,
                Phase = phase,
                Files = DeployRules.FilesForPhase(definition, phase),
                // Dá para baixar durante toda a execução (mais retomadas).
                DownloadToken = _tokens.GetToken(now.Add(timeout).AddHours(1), [target.DeviceID])
            };

            try
            {
                await _agentHub.Clients.Client(connectionId).RunDeployment(instruction);
                sent++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not send deployment {targetId} to {deviceId}.", target.ID, target.DeviceID);
                target.Status = DeployTargetStatuses.Pending;
                target.Attempts--;
                target.Message = "Falha ao enviar; tenta de novo na próxima rodada.";
                await db.SaveChangesAsync();
            }
        }

        if (sent > 0)
        {
            _logger.LogInformation("Deployment {job}: sent to {count} computer(s).", job.Name, sent);
        }
        return sent;
    }

    public const string OldAgentMessage = "Agente antigo: atualize o agente deste computador para receber pacotes.";
}
