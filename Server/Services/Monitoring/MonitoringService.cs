using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Server.Hubs;
using Remotely.Server.Services.Dashboard;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models.Diagnostics;
using Remotely.Shared.Models.Inventory;
using Remotely.Shared.Models.Monitoring;
using Remotely.Shared.Protocol;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Remotely.Server.Services.Monitoring;

public interface IMonitoringService
{
    Task<List<MonitorRule>> GetRules(string organizationId);
    Task<Result<MonitorRule>> SaveRule(string organizationId, MonitorRule rule, string? userName);
    Task<Result> DeleteRule(string organizationId, string ruleId);
    Task<Result> SetRuleEnabled(string organizationId, string ruleId, bool enabled);

    /// <summary>Incidentes abertos (e pendentes, se pedido) e os resolvidos nos últimos dias.</summary>
    Task<List<MonitorIncident>> GetIncidents(string organizationId, int resolvedDays = 14);
    Task<Result> Acknowledge(string organizationId, string incidentId, string userName);

    Task<List<MaintenanceWindow>> GetMaintenance(string organizationId);
    Task<Result<MaintenanceWindow>> StartMaintenance(string organizationId, string? deviceId, string? groupId, DateTimeOffset? endsAt, string? note, string? userName);
    Task<Result> EndMaintenance(string organizationId, string windowId);

    /// <summary>Manda um aviso de teste pelos canais da regra (sem salvar nada).</summary>
    Task<Result<string>> SendTest(string organizationId, MonitorRule rule);

    /// <summary>Uma rodada de verificação (o MonitorWorker chama a cada minuto).</summary>
    Task RunOnce(DateTimeOffset now, CancellationToken cancellationToken = default);
}

/// <summary>
/// Monitoramento: avalia as regras a cada minuto, abre e resolve incidentes, respeita o modo manutenção
/// e avisa por alerta no painel, e-mail e webhook.
/// </summary>
public class MonitoringService : IMonitoringService
{
    /// <summary>Serviços são lidos no agente no máximo a cada 2 minutos por computador.</summary>
    private static readonly TimeSpan ServiceCheckInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan KeepResolved = TimeSpan.FromDays(60);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private readonly IAppDbFactory _dbFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly ILogger<MonitoringService> _logger;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, Dictionary<string, string> States)> _serviceCache = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset CollectedAt, string[] Names)> _softwareCache = new();
    private readonly ConcurrentDictionary<string, double?> _batteryCache = new();
    private readonly SemaphoreSlim _runLock = new(1, 1);
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    /// <summary>
    /// Offline só conta a partir de quando o servidor subiu: com o servidor fora do ar, não dá para saber
    /// quem estava online (evita uma enxurrada de avisos depois de reiniciar o servidor).
    /// </summary>
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;

    public MonitoringService(
        IAppDbFactory dbFactory,
        IServiceScopeFactory scopeFactory,
        IHttpClientFactory httpClientFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        ILogger<MonitoringService> logger)
    {
        _dbFactory = dbFactory;
        _scopeFactory = scopeFactory;
        _httpClientFactory = httpClientFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _logger = logger;
    }

    public async Task<List<MonitorRule>> GetRules(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.MonitorRules.AsNoTracking().Where(x => x.OrganizationID == organizationId).ToListAsync())
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<Result<MonitorRule>> SaveRule(string organizationId, MonitorRule rule, string? userName)
    {
        rule.Name = rule.Name?.Trim() ?? string.Empty;
        rule.Target = string.IsNullOrWhiteSpace(rule.Target) ? null : rule.Target.Trim();
        rule.EmailTo = string.Join(", ", MonitorLogic.SplitEmails(rule.EmailTo));
        rule.WebhookUrl = string.IsNullOrWhiteSpace(rule.WebhookUrl) ? null : rule.WebhookUrl.Trim();
        rule.WebhookSecret = string.IsNullOrWhiteSpace(rule.WebhookSecret) ? null : rule.WebhookSecret.Trim();
        rule.DeviceGroupID = string.IsNullOrWhiteSpace(rule.DeviceGroupID) ? null : rule.DeviceGroupID;
        if (!MonitorKinds.UsesThreshold(rule.Kind) && rule.Kind != MonitorKinds.Geofence)
        {
            rule.Threshold = 0;
        }
        if (MonitorKinds.UsesSoftware(rule.Kind))
        {
            rule.Target = string.Join(", ", MonitorLogic.SplitSoftware(rule.Target));
        }
        else if (rule.Kind == MonitorKinds.Geofence)
        {
            rule.Target = MonitorLogic.ParseCenter(rule.Target) is { } center
                ? MonitorLogic.FormatCenter(center.Latitude, center.Longitude)
                : rule.Target;
        }
        else if (rule.Kind != MonitorKinds.Service)
        {
            rule.Target = null;
        }

        if (MonitorLogic.Validate(rule) is { } error)
        {
            return Result.Fail<MonitorRule>(error);
        }

        using var db = _dbFactory.GetContext();
        if (rule.DeviceGroupID is not null &&
            !await db.DeviceGroups.AnyAsync(x => x.ID == rule.DeviceGroupID && x.OrganizationID == organizationId))
        {
            return Result.Fail<MonitorRule>("Grupo não encontrado.");
        }

        var now = DateTimeOffset.Now;
        var existing = string.IsNullOrEmpty(rule.ID)
            ? null
            : await db.MonitorRules.FirstOrDefaultAsync(x => x.ID == rule.ID && x.OrganizationID == organizationId);

        if (existing is null)
        {
            rule.ID = Guid.NewGuid().ToString();
            rule.OrganizationID = organizationId;
            rule.CreatedAt = now;
            rule.CreatedBy = userName;
            rule.UpdatedAt = now;
            db.MonitorRules.Add(rule);
            await db.SaveChangesAsync();
            _logger.LogInformation("Monitor rule {name} ({kind}) created by {user}.", rule.Name, rule.Kind, userName);
            return Result.Ok(rule);
        }

        var kindChanged = existing.Kind != rule.Kind || existing.Target != rule.Target || existing.DeviceGroupID != rule.DeviceGroupID;
        existing.Name = rule.Name;
        existing.Enabled = rule.Enabled;
        existing.Kind = rule.Kind;
        existing.Threshold = rule.Threshold;
        existing.Minutes = rule.Minutes;
        existing.Target = rule.Target;
        existing.DeviceGroupID = rule.DeviceGroupID;
        existing.Severity = rule.Severity;
        existing.CreateAlert = rule.CreateAlert;
        existing.EmailTo = rule.EmailTo;
        existing.WebhookUrl = rule.WebhookUrl;
        existing.WebhookSecret = rule.WebhookSecret;
        existing.RemindMinutes = rule.RemindMinutes;
        existing.NotifyResolved = rule.NotifyResolved;
        existing.UpdatedAt = now;

        if (kindChanged || !rule.Enabled)
        {
            // A regra mudou de sentido: o que estava aberto por ela não vale mais.
            await CloseIncidents(db, existing.ID, now);
        }

        await db.SaveChangesAsync();
        _logger.LogInformation("Monitor rule {name} ({kind}) updated by {user}.", existing.Name, existing.Kind, userName);
        return Result.Ok(existing);
    }

    public async Task<Result> DeleteRule(string organizationId, string ruleId)
    {
        using var db = _dbFactory.GetContext();
        var rule = await db.MonitorRules.FirstOrDefaultAsync(x => x.ID == ruleId && x.OrganizationID == organizationId);
        if (rule is null)
        {
            return Result.Fail("Regra não encontrada.");
        }
        await CloseIncidents(db, rule.ID, DateTimeOffset.Now);
        db.MonitorRules.Remove(rule);
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> SetRuleEnabled(string organizationId, string ruleId, bool enabled)
    {
        using var db = _dbFactory.GetContext();
        var rule = await db.MonitorRules.FirstOrDefaultAsync(x => x.ID == ruleId && x.OrganizationID == organizationId);
        if (rule is null)
        {
            return Result.Fail("Regra não encontrada.");
        }
        rule.Enabled = enabled;
        rule.UpdatedAt = DateTimeOffset.Now;
        if (!enabled)
        {
            await CloseIncidents(db, rule.ID, DateTimeOffset.Now);
        }
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<List<MonitorIncident>> GetIncidents(string organizationId, int resolvedDays = 14)
    {
        using var db = _dbFactory.GetContext();
        // DateTimeOffset não é comparado no SQLite: filtra em memória (a limpeza mantém a tabela pequena).
        var since = DateTimeOffset.Now.AddDays(-resolvedDays);
        return (await db.MonitorIncidents.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId)
                .ToListAsync())
            .Where(x => x.ResolvedAt is null || x.ResolvedAt >= since)
            .OrderBy(x => x.ResolvedAt is null ? 0 : 1)
            .ThenByDescending(x => x.ResolvedAt ?? x.OpenedAt ?? x.StartedAt)
            .ToList();
    }

    public async Task<Result> Acknowledge(string organizationId, string incidentId, string userName)
    {
        using var db = _dbFactory.GetContext();
        var incident = await db.MonitorIncidents.FirstOrDefaultAsync(x => x.ID == incidentId && x.OrganizationID == organizationId);
        if (incident is null)
        {
            return Result.Fail("Incidente não encontrado.");
        }
        incident.AcknowledgedAt = DateTimeOffset.Now;
        incident.AcknowledgedBy = userName;
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<List<MaintenanceWindow>> GetMaintenance(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        var now = DateTimeOffset.Now;
        return (await db.MaintenanceWindows.AsNoTracking().Where(x => x.OrganizationID == organizationId).ToListAsync())
            .Where(x => x.EndsAt is null || x.EndsAt > now)
            .OrderBy(x => x.StartsAt)
            .ToList();
    }

    public async Task<Result<MaintenanceWindow>> StartMaintenance(
        string organizationId,
        string? deviceId,
        string? groupId,
        DateTimeOffset? endsAt,
        string? note,
        string? userName)
    {
        if (string.IsNullOrEmpty(deviceId) == string.IsNullOrEmpty(groupId))
        {
            return Result.Fail<MaintenanceWindow>("Escolha um computador ou um grupo.");
        }
        var now = DateTimeOffset.Now;
        if (endsAt is not null && endsAt <= now)
        {
            return Result.Fail<MaintenanceWindow>("O fim precisa ser no futuro.");
        }

        using var db = _dbFactory.GetContext();
        if (deviceId is not null && !await db.Devices.AnyAsync(x => x.ID == deviceId && x.OrganizationID == organizationId))
        {
            return Result.Fail<MaintenanceWindow>("Computador não encontrado.");
        }
        if (groupId is not null && !await db.DeviceGroups.AnyAsync(x => x.ID == groupId && x.OrganizationID == organizationId))
        {
            return Result.Fail<MaintenanceWindow>("Grupo não encontrado.");
        }

        var window = new MaintenanceWindow
        {
            OrganizationID = organizationId,
            DeviceID = string.IsNullOrEmpty(deviceId) ? null : deviceId,
            DeviceGroupID = string.IsNullOrEmpty(groupId) ? null : groupId,
            StartsAt = now,
            EndsAt = endsAt,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(500, note.Trim().Length)],
            CreatedAt = now,
            CreatedBy = userName
        };
        db.MaintenanceWindows.Add(window);
        await db.SaveChangesAsync();
        _logger.LogInformation("Maintenance started for device {device} / group {group} until {end} by {user}.",
            deviceId, groupId, endsAt?.ToString("u") ?? "manual end", userName);
        return Result.Ok(window);
    }

    public async Task<Result> EndMaintenance(string organizationId, string windowId)
    {
        using var db = _dbFactory.GetContext();
        var window = await db.MaintenanceWindows.FirstOrDefaultAsync(x => x.ID == windowId && x.OrganizationID == organizationId);
        if (window is null)
        {
            return Result.Fail("Manutenção não encontrada.");
        }
        window.EndsAt = DateTimeOffset.Now;
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result<string>> SendTest(string organizationId, MonitorRule rule)
    {
        var copy = new MonitorRule
        {
            ID = string.IsNullOrEmpty(rule.ID) ? "teste" : rule.ID,
            Name = string.IsNullOrWhiteSpace(rule.Name) ? "Regra de teste" : rule.Name,
            Kind = rule.Kind,
            Severity = rule.Severity,
            Threshold = rule.Threshold,
            Minutes = rule.Minutes,
            Target = rule.Target,
            CreateAlert = false,
            EmailTo = rule.EmailTo,
            WebhookUrl = rule.WebhookUrl?.Trim(),
            WebhookSecret = rule.WebhookSecret?.Trim()
        };
        if (!string.IsNullOrWhiteSpace(copy.WebhookUrl) && !MonitorLogic.IsWebhookUrl(copy.WebhookUrl))
        {
            return Result.Fail<string>("O webhook precisa ser um endereço http:// ou https:// completo.");
        }
        if (MonitorLogic.SplitEmails(copy.EmailTo).Count == 0 && string.IsNullOrWhiteSpace(copy.WebhookUrl))
        {
            return Result.Fail<string>("Preencha um e-mail ou um webhook para testar.");
        }

        var now = DateTimeOffset.Now;
        var device = new Device { ID = "00000000-0000-0000-0000-000000000000", DeviceName = "COMPUTADOR-TESTE", OrganizationID = organizationId, Platform = "Windows" };
        var incident = new MonitorIncident
        {
            ID = "teste",
            RuleID = copy.ID,
            RuleName = copy.Name,
            Kind = copy.Kind,
            Severity = copy.Severity,
            DeviceID = device.ID,
            DeviceName = device.DeviceName,
            StartedAt = now,
            OpenedAt = now,
            LastSeenAt = now,
            Message = "Este é um aviso de teste do Remotely."
        };
        var results = await Notify(copy, incident, device, null, MonitorEvents.Test);
        return results.Any(x => !x.Ok)
            ? Result.Fail<string>(string.Join(" · ", results.Select(x => x.Text)))
            : Result.Ok(string.Join(" · ", results.Select(x => x.Text)));
    }

    public async Task RunOnce(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (!await _runLock.WaitAsync(0, cancellationToken))
        {
            return;
        }
        try
        {
            using var db = _dbFactory.GetContext();
            var rules = await db.MonitorRules.Where(x => x.Enabled).ToListAsync(cancellationToken);
            var orgIds = rules.Select(x => x.OrganizationID).Distinct().ToList();

            foreach (var orgId in orgIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await RunForOrganization(db, orgId, rules.Where(x => x.OrganizationID == orgId).ToList(), now, cancellationToken);
            }

            // Incidentes de regras que sumiram ou foram desligadas: fecha sem avisar.
            var ruleIds = rules.Select(x => x.ID).ToHashSet();
            var orphans = await db.MonitorIncidents.Where(x => x.ResolvedAt == null).ToListAsync(cancellationToken);
            foreach (var orphan in orphans.Where(x => !ruleIds.Contains(x.RuleID)))
            {
                Close(db, orphan, now);
            }
            await db.SaveChangesAsync(cancellationToken);

            if (now - _lastCleanup > TimeSpan.FromHours(6))
            {
                _lastCleanup = now;
                await Cleanup(db, now, cancellationToken);
            }
        }
        finally
        {
            _runLock.Release();
        }
    }

    private async Task RunForOrganization(AppDb db, string orgId, List<MonitorRule> rules, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var devices = await db.Devices.AsNoTracking()
            .Include(x => x.DeviceGroup)
            .Where(x => x.OrganizationID == orgId)
            .ToListAsync(cancellationToken);
        var windows = await db.MaintenanceWindows.AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .ToListAsync(cancellationToken);
        var incidents = (await db.MonitorIncidents
                .Where(x => x.OrganizationID == orgId && x.ResolvedAt == null)
                .ToListAsync(cancellationToken))
            .GroupBy(x => (x.RuleID, x.DeviceID))
            .ToDictionary(x => x.Key, x => x.OrderByDescending(i => i.StartedAt).First());

        var serviceTargets = rules.Where(x => x.Kind == MonitorKinds.Service).ToList();
        var deviceIds = devices.Select(x => x.ID).ToList();
        var software = rules.Any(x => MonitorKinds.UsesSoftware(x.Kind))
            ? await LoadSoftware(db, deviceIds, cancellationToken)
            : new Dictionary<string, string[]>();
        var batteries = rules.Any(x => x.Kind == MonitorKinds.Battery)
            ? await LoadBatteryHealth(db, deviceIds, cancellationToken)
            : new Dictionary<string, double?>();
        var positions = rules.Any(x => x.Kind == MonitorKinds.Geofence)
            ? await LoadPositions(db, orgId, cancellationToken)
            : new Dictionary<string, MonitorPosition>();
        var notifications = new List<(MonitorRule Rule, MonitorIncident Incident, Device Device, string Event)>();

        foreach (var device in devices)
        {
            if (MonitorLogic.ActiveMaintenance(windows, device.ID, device.DeviceGroupID, now) is not null)
            {
                // Em manutenção: nada muda e ninguém é avisado.
                continue;
            }

            Dictionary<string, string>? serviceStates = null;
            if (device.IsOnline && serviceTargets.Any(x => MonitorLogic.AppliesTo(x, device)))
            {
                serviceStates = await GetServiceStates(device.ID, now, cancellationToken);
            }

            foreach (var rule in rules.Where(x => MonitorLogic.AppliesTo(x, device)))
            {
                string? serviceState = null;
                if (rule.Kind == MonitorKinds.Service)
                {
                    if (serviceStates is null || !serviceStates.TryGetValue(rule.Target ?? string.Empty, out serviceState))
                    {
                        // Sem a lista do agente ou serviço não instalado neste computador: não avalia.
                        continue;
                    }
                }

                var snapshot = new MonitorSnapshot(
                    device.IsOnline,
                    device.LastOnline > _startedAt ? device.LastOnline : _startedAt,
                    Math.Clamp(device.CpuUtilization * 100, 0, 100),
                    device.TotalMemory > 0 ? Math.Clamp(100 * device.UsedMemory / device.TotalMemory, 0, 100) : null,
                    DashboardService.FreePercent(device),
                    serviceState,
                    batteries.TryGetValue(device.ID, out var battery) ? battery : null,
                    software.TryGetValue(device.ID, out var names) ? names : null,
                    positions.TryGetValue(device.ID, out var position) ? position : null);

                var check = MonitorLogic.Evaluate(rule, snapshot, now);
                if (check is null)
                {
                    continue;
                }

                incidents.TryGetValue((rule.ID, device.ID), out var incident);
                var @event = Step(db, rule, device, incident, check, now, out var updated);
                if (updated is not null)
                {
                    incidents[(rule.ID, device.ID)] = updated;
                }
                if (@event is not null && updated is not null)
                {
                    notifications.Add((rule, updated, device, @event));
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var (rule, incident, device, @event) in notifications)
        {
            await Notify(rule, incident, device, device.DeviceGroup?.Name, @event);
        }
    }

    /// <summary>
    /// Avança o incidente da regra no computador. Devolve o evento a avisar (ou null).
    /// </summary>
    internal static string? Step(AppDb db, MonitorRule rule, Device device, MonitorIncident? incident, MonitorCheck check, DateTimeOffset now, out MonitorIncident? updated)
    {
        updated = incident;
        if (!check.Breached)
        {
            if (incident is null)
            {
                return null;
            }
            if (incident.OpenedAt is null)
            {
                // Pendente que passou antes do tempo mínimo: some sem aviso.
                db.MonitorIncidents.Remove(incident);
                updated = null;
                return null;
            }
            incident.ResolvedAt = now;
            incident.LastSeenAt = now;
            incident.Message = check.Message;
            return rule.NotifyResolved ? MonitorEvents.Resolved : null;
        }

        if (incident is null)
        {
            incident = new MonitorIncident
            {
                OrganizationID = rule.OrganizationID,
                RuleID = rule.ID,
                RuleName = rule.Name,
                Kind = rule.Kind,
                Severity = rule.Severity,
                DeviceID = device.ID,
                DeviceName = device.DeviceName,
                StartedAt = now,
                LastSeenAt = now
            };
            db.MonitorIncidents.Add(incident);
        }

        updated = incident;
        incident.LastSeenAt = now;
        incident.Value = check.Value;
        incident.Message = check.Message.Length > 500 ? check.Message[..500] : check.Message;
        incident.DeviceName = device.DeviceName;

        if (incident.OpenedAt is null)
        {
            if (now - incident.StartedAt >= MonitorLogic.PendingFor(rule))
            {
                incident.OpenedAt = now;
                incident.LastNotifiedAt = now;
                return MonitorEvents.Opened;
            }
            return null;
        }

        if (rule.RemindMinutes > 0 && incident.AcknowledgedAt is null &&
            now - (incident.LastNotifiedAt ?? incident.OpenedAt.Value) >= TimeSpan.FromMinutes(rule.RemindMinutes))
        {
            incident.LastNotifiedAt = now;
            return MonitorEvents.Reminder;
        }
        return null;
    }

    /// <summary>Nomes dos programas do último inventário de cada computador (cache até o inventário mudar).</summary>
    private async Task<Dictionary<string, string[]>> LoadSoftware(AppDb db, List<string> deviceIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string[]>();
        var stamps = await db.DeviceInventories.AsNoTracking()
            .Where(x => deviceIds.Contains(x.DeviceID))
            .Select(x => new { x.DeviceID, x.CollectedAt })
            .ToListAsync(cancellationToken);
        foreach (var stamp in stamps)
        {
            if (!_softwareCache.TryGetValue(stamp.DeviceID, out var cached) || cached.CollectedAt != stamp.CollectedAt)
            {
                var data = await db.DeviceInventories.AsNoTracking()
                    .Where(x => x.DeviceID == stamp.DeviceID)
                    .Select(x => x.Data)
                    .FirstOrDefaultAsync(cancellationToken);
                var names = InventorySerializer.FromJson(data)?.Software
                    .Select(x => x.Name)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray() ?? [];
                cached = (stamp.CollectedAt, names);
                _softwareCache[stamp.DeviceID] = cached;
            }
            result[stamp.DeviceID] = cached.Names;
        }
        return result;
    }

    /// <summary>Menor capacidade da bateria no último diagnóstico com o teste de bateria de cada computador.</summary>
    private async Task<Dictionary<string, double?>> LoadBatteryHealth(AppDb db, List<string> deviceIds, CancellationToken cancellationToken)
    {
        var runs = (await db.DeviceDiagnosticRuns.AsNoTracking()
                .Where(x => deviceIds.Contains(x.DeviceID) && x.FinishedAt != null && x.Tests.Contains(DiagnosticTests.Battery))
                .Select(x => new { x.ID, x.DeviceID, x.FinishedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.DeviceID)
            .Select(x => x.OrderByDescending(r => r.FinishedAt).First())
            .ToList();

        var result = new Dictionary<string, double?>();
        foreach (var run in runs)
        {
            if (!_batteryCache.TryGetValue(run.ID, out var health))
            {
                var data = await db.DeviceDiagnosticRuns.AsNoTracking()
                    .Where(x => x.ID == run.ID)
                    .Select(x => x.Data)
                    .FirstOrDefaultAsync(cancellationToken);
                health = BatteryHealth.LowestCapacityPercent(DiagnosticSerializer.FromJson(data));
                _batteryCache[run.ID] = health;
            }
            result[run.DeviceID] = health;
        }
        return result;
    }

    private static async Task<Dictionary<string, MonitorPosition>> LoadPositions(AppDb db, string orgId, CancellationToken cancellationToken) =>
        (await db.DeviceLocations.AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .Select(x => new { x.DeviceID, x.Latitude, x.Longitude, x.CapturedAt })
            .ToListAsync(cancellationToken))
        .GroupBy(x => x.DeviceID)
        .Select(x => x.OrderByDescending(p => p.CapturedAt).First())
        .ToDictionary(x => x.DeviceID, x => new MonitorPosition(x.Latitude, x.Longitude, x.CapturedAt));

    private async Task<Dictionary<string, string>?> GetServiceStates(string deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_serviceCache.TryGetValue(deviceId, out var cached) && now - cached.At < ServiceCheckInterval)
        {
            return cached.States;
        }
        if (!_sessionCache.HasCapability(deviceId, AgentCapabilities.SystemTools) ||
            !_sessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            return null;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var list = await _agentHub.Clients.Client(connectionId).GetServices(timeout.Token);
            if (list is null || list.Error is not null)
            {
                return null;
            }
            var states = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var service in list.Services)
            {
                states.TryAdd(service.Name, service.State);
                if (!string.IsNullOrWhiteSpace(service.DisplayName))
                {
                    states.TryAdd(service.DisplayName, service.State);
                }
            }
            _serviceCache[deviceId] = (now, states);
            return states;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read services of {deviceId} for monitoring.", deviceId);
            return null;
        }
    }

    private sealed record Delivery(bool Ok, string Text);

    private async Task<List<Delivery>> Notify(MonitorRule rule, MonitorIncident incident, Device device, string? groupName, string @event)
    {
        var results = new List<Delivery>();
        var deviceName = string.IsNullOrWhiteSpace(device.Alias) ? device.DeviceName ?? device.ID : $"{device.Alias} ({device.DeviceName})";
        var title = @event switch
        {
            MonitorEvents.Resolved => $"Resolvido: {MonitorKinds.Label(rule.Kind)} em {deviceName}",
            MonitorEvents.Reminder => $"Continua: {MonitorKinds.Label(rule.Kind)} em {deviceName}",
            MonitorEvents.Test => $"Teste: {rule.Name}",
            _ => $"[{MonitorSeverities.Label(rule.Severity)}] {MonitorKinds.Label(rule.Kind)} em {deviceName}"
        };

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
            var settings = await dataService.GetSettings();
            var baseUrl = settings.ServerUrl?.TrimEnd('/');
            var deviceUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : $"{baseUrl}/device-details/{device.ID}";

            if (rule.CreateAlert && @event == MonitorEvents.Opened)
            {
                await dataService.AddAlert(device.ID, rule.OrganizationID, $"{title}: {incident.Message}", $"Regra: {rule.Name}");
                results.Add(new Delivery(true, "alerta criado"));
            }

            var emails = MonitorLogic.SplitEmails(rule.EmailTo);
            if (emails.Count > 0)
            {
                var sender = scope.ServiceProvider.GetRequiredService<IEmailSenderEx>();
                var html = EmailBody(rule, incident, deviceName, groupName, deviceUrl, @event);
                var sent = 0;
                foreach (var email in emails)
                {
                    if (await sender.SendEmailAsync(email, title, html, rule.OrganizationID))
                    {
                        sent++;
                    }
                }
                results.Add(new Delivery(sent == emails.Count,
                    sent == emails.Count ? $"e-mail enviado ({sent})" : $"e-mail: {emails.Count - sent} de {emails.Count} falharam (confira o SMTP)"));
            }

            if (!string.IsNullOrWhiteSpace(rule.WebhookUrl))
            {
                results.Add(await PostWebhook(rule, incident, device, groupName, deviceUrl, title, @event));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while notifying monitor incident {incident} ({event}).", incident.ID, @event);
            results.Add(new Delivery(false, "erro ao avisar: " + ex.Message));
        }

        return results;
    }

    private async Task<Delivery> PostWebhook(
        MonitorRule rule,
        MonitorIncident incident,
        Device device,
        string? groupName,
        string? deviceUrl,
        string title,
        string @event)
    {
        var now = DateTimeOffset.Now;
        var payload = new MonitorWebhookPayload
        {
            Event = @event,
            Title = title,
            Message = incident.Message,
            SentAt = now,
            Rule = new MonitorWebhookRule
            {
                Id = rule.ID,
                Name = rule.Name,
                Kind = rule.Kind,
                Severity = rule.Severity,
                Threshold = MonitorKinds.UsesThreshold(rule.Kind) ? rule.Threshold : null,
                Minutes = rule.Minutes,
                Target = rule.Target
            },
            Device = new MonitorWebhookDevice
            {
                Id = device.ID,
                Name = device.DeviceName,
                Alias = device.Alias,
                Group = groupName,
                Platform = device.Platform,
                OperatingSystem = device.OSDescription,
                LastUser = device.CurrentUser,
                Url = deviceUrl
            },
            Incident = new MonitorWebhookIncident
            {
                Id = incident.ID,
                Status = incident.ResolvedAt is not null ? "resolved" : "open",
                Value = incident.Value,
                StartedAt = incident.StartedAt,
                OpenedAt = incident.OpenedAt,
                ResolvedAt = incident.ResolvedAt,
                DurationMinutes = (int)Math.Max(0, ((incident.ResolvedAt ?? now) - incident.StartedAt).TotalMinutes)
            }
        };

        var body = JsonSerializer.Serialize(payload, _json);
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Post, rule.WebhookUrl!.Trim());
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            request.Headers.TryAddWithoutValidation(MonitorLogic.EventHeader, @event);
            if (!string.IsNullOrWhiteSpace(rule.WebhookSecret))
            {
                request.Headers.TryAddWithoutValidation(MonitorLogic.SignatureHeader, MonitorLogic.Sign(rule.WebhookSecret, body));
            }
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Monitor webhook for rule {rule} returned {status}.", rule.Name, (int)response.StatusCode);
                return new Delivery(false, $"webhook respondeu {(int)response.StatusCode}");
            }
            return new Delivery(true, "webhook enviado");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Monitor webhook for rule {rule} failed.", rule.Name);
            return new Delivery(false, "webhook falhou: " + ex.Message);
        }
    }

    private static string EmailBody(MonitorRule rule, MonitorIncident incident, string deviceName, string? groupName, string? deviceUrl, string @event)
    {
        static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
        var color = @event == MonitorEvents.Resolved ? "#16a34a" : rule.Severity == MonitorSeverities.Critical ? "#dc2626" : "#d97706";
        var heading = @event switch
        {
            MonitorEvents.Resolved => "Resolvido",
            MonitorEvents.Reminder => "Ainda acontecendo",
            MonitorEvents.Test => "Aviso de teste",
            _ => MonitorSeverities.Label(rule.Severity)
        };
        var duration = MonitorLogic.Duration(((incident.ResolvedAt ?? DateTimeOffset.Now) - incident.StartedAt).TotalMinutes);
        var link = deviceUrl is null ? string.Empty : $"<p><a href=\"{Enc(deviceUrl)}\">Abrir o computador no Remotely</a></p>";
        return $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#111">
              <p style="margin:0 0 12px"><span style="background:{color};color:#fff;border-radius:4px;padding:2px 8px;font-weight:600">{Enc(heading)}</span></p>
              <p style="font-size:16px;margin:0 0 8px"><strong>{Enc(MonitorKinds.Label(rule.Kind))}</strong> em <strong>{Enc(deviceName)}</strong></p>
              <p style="margin:0 0 12px">{Enc(incident.Message)}</p>
              <ul style="padding-left:18px;margin:0 0 12px">
                <li>Regra: {Enc(rule.Name)} ({Enc(MonitorLogic.Describe(rule))})</li>
                <li>Grupo: {Enc(groupName ?? "sem grupo")}</li>
                <li>Início: {incident.StartedAt.ToLocalTime():dd/MM/yyyy HH:mm}</li>
                <li>Duração: {Enc(duration)}</li>
              </ul>
              {link}
            </div>
            """;
    }

    private static async Task CloseIncidents(AppDb db, string ruleId, DateTimeOffset now)
    {
        var open = await db.MonitorIncidents.Where(x => x.RuleID == ruleId && x.ResolvedAt == null).ToListAsync();
        foreach (var incident in open)
        {
            Close(db, incident, now);
        }
    }

    private static void Close(AppDb db, MonitorIncident incident, DateTimeOffset now)
    {
        if (incident.OpenedAt is null)
        {
            db.MonitorIncidents.Remove(incident);
            return;
        }
        incident.ResolvedAt = now;
        incident.Message = "Encerrado: a regra mudou, foi desligada ou removida.";
    }

    private async Task Cleanup(AppDb db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var oldIncidents = (await db.MonitorIncidents.Where(x => x.ResolvedAt != null).ToListAsync(cancellationToken))
            .Where(x => now - x.ResolvedAt!.Value > KeepResolved)
            .ToList();
        db.MonitorIncidents.RemoveRange(oldIncidents);

        var oldWindows = (await db.MaintenanceWindows.Where(x => x.EndsAt != null).ToListAsync(cancellationToken))
            .Where(x => now - x.EndsAt!.Value > KeepResolved)
            .ToList();
        db.MaintenanceWindows.RemoveRange(oldWindows);

        foreach (var key in _serviceCache.Keys)
        {
            if (_serviceCache.TryGetValue(key, out var value) && now - value.At > TimeSpan.FromHours(1))
            {
                _serviceCache.TryRemove(key, out _);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (oldIncidents.Count + oldWindows.Count > 0)
        {
            _logger.LogInformation("Monitoring cleanup removed {incidents} incident(s) and {windows} maintenance window(s).",
                oldIncidents.Count, oldWindows.Count);
        }
    }
}

/// <summary>Roda o monitoramento a cada minuto.</summary>
public class MonitorWorker : BackgroundService
{
    private readonly IMonitoringService _monitoring;
    private readonly ILogger<MonitorWorker> _logger;

    public MonitorWorker(IMonitoringService monitoring, ILogger<MonitorWorker> logger)
    {
        _monitoring = monitoring;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Dá tempo dos agentes reconectarem: sem isso, todos pareceriam offline ao subir o servidor.
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await _monitoring.RunOnce(DateTimeOffset.Now, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while running monitoring.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
