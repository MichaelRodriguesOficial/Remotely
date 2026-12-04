using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Server.Services.Compliance;
using Remotely.Shared.Entities;
using Remotely.Shared.Models;
using Remotely.Shared.Models.Monitoring;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Remotely.Server.Services.Reports;

/// <summary>Conteúdo de um relatório: título, colunas e linhas.</summary>
public sealed record ReportTable(string Title, string Subtitle, string[] Columns, List<string?[]> Rows);

public interface IReportScheduleService
{
    Task<List<ReportSchedule>> GetSchedules(string organizationId);
    Task<Result<ReportSchedule>> Save(string organizationId, ReportSchedule schedule, string userName);
    Task<Result> Delete(string organizationId, string scheduleId);

    /// <summary>Monta o relatório agora (para a prévia e para o envio).</summary>
    Task<ReportTable> Build(ReportSchedule schedule, DateTimeOffset now);

    /// <summary>Envia agora (sem mexer no próximo envio).</summary>
    Task<Result<string>> SendNow(string organizationId, string scheduleId);

    /// <summary>Envia os relatórios vencidos (o worker chama a cada minuto).</summary>
    Task<int> RunDue(DateTimeOffset now, CancellationToken cancellationToken = default);
}

public class ReportScheduleService : IReportScheduleService
{
    public const int MaxRows = 5000;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly IAppDbFactory _dbFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ReportScheduleService> _logger;
    private readonly SemaphoreSlim _runLock = new(1, 1);

    public ReportScheduleService(
        IAppDbFactory dbFactory,
        IServiceScopeFactory scopeFactory,
        IHttpClientFactory httpClientFactory,
        ILogger<ReportScheduleService> logger)
    {
        _dbFactory = dbFactory;
        _scopeFactory = scopeFactory;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<List<ReportSchedule>> GetSchedules(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.ReportSchedules.AsNoTracking().Where(x => x.OrganizationID == organizationId).ToListAsync())
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<Result<ReportSchedule>> Save(string organizationId, ReportSchedule schedule, string userName)
    {
        schedule.Name = schedule.Name?.Trim() ?? string.Empty;
        schedule.EmailTo = string.Join(", ", MonitorLogic.SplitEmails(schedule.EmailTo));
        schedule.WebhookUrl = string.IsNullOrWhiteSpace(schedule.WebhookUrl) ? null : schedule.WebhookUrl.Trim();
        schedule.WebhookSecret = string.IsNullOrWhiteSpace(schedule.WebhookSecret) ? null : schedule.WebhookSecret.Trim();
        schedule.DeviceGroupID = string.IsNullOrWhiteSpace(schedule.DeviceGroupID) ? null : schedule.DeviceGroupID;
        if (schedule.Frequency == ReportFrequencies.Daily)
        {
            schedule.Day = 0;
        }
        if (ReportScheduleRules.Validate(schedule) is { } error)
        {
            return Result.Fail<ReportSchedule>(error);
        }

        using var db = _dbFactory.GetContext();
        if (schedule.DeviceGroupID is not null &&
            !await db.DeviceGroups.AnyAsync(x => x.ID == schedule.DeviceGroupID && x.OrganizationID == organizationId))
        {
            return Result.Fail<ReportSchedule>("Grupo não encontrado.");
        }

        var existing = string.IsNullOrEmpty(schedule.ID)
            ? null
            : await db.ReportSchedules.FirstOrDefaultAsync(x => x.ID == schedule.ID && x.OrganizationID == organizationId);
        if (existing is null)
        {
            existing = new ReportSchedule
            {
                OrganizationID = organizationId,
                CreatedBy = userName,
                CreatedAt = DateTimeOffset.Now
            };
            db.ReportSchedules.Add(existing);
        }

        existing.Name = schedule.Name;
        existing.Enabled = schedule.Enabled;
        existing.Kind = schedule.Kind;
        existing.Frequency = schedule.Frequency;
        existing.Day = schedule.Day;
        existing.Hour = schedule.Hour;
        existing.DeviceGroupID = schedule.DeviceGroupID;
        existing.EmailTo = schedule.EmailTo;
        existing.WebhookUrl = schedule.WebhookUrl;
        existing.WebhookSecret = schedule.WebhookSecret;
        existing.NextRunAt = existing.Enabled ? ReportScheduleRules.NextRun(existing, DateTimeOffset.Now) : null;
        await db.SaveChangesAsync();
        return Result.Ok(existing);
    }

    public async Task<Result> Delete(string organizationId, string scheduleId)
    {
        using var db = _dbFactory.GetContext();
        var schedule = await db.ReportSchedules.FirstOrDefaultAsync(x => x.ID == scheduleId && x.OrganizationID == organizationId);
        if (schedule is null)
        {
            return Result.Fail("Relatório não encontrado.");
        }
        db.ReportSchedules.Remove(schedule);
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result<string>> SendNow(string organizationId, string scheduleId)
    {
        ReportSchedule? schedule;
        using (var db = _dbFactory.GetContext())
        {
            schedule = await db.ReportSchedules.AsNoTracking().FirstOrDefaultAsync(x => x.ID == scheduleId && x.OrganizationID == organizationId);
        }
        if (schedule is null)
        {
            return Result.Fail<string>("Relatório não encontrado.");
        }
        var (success, message) = await Deliver(schedule, DateTimeOffset.Now);
        await Record(schedule.ID, DateTimeOffset.Now, success, message, advance: false);
        return success ? Result.Ok(message) : Result.Fail<string>(message);
    }

    public async Task<int> RunDue(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (!await _runLock.WaitAsync(0, cancellationToken))
        {
            return 0;
        }
        try
        {
            List<ReportSchedule> due;
            using (var db = _dbFactory.GetContext())
            {
                due = (await db.ReportSchedules.AsNoTracking().Where(x => x.Enabled).ToListAsync(cancellationToken))
                    .Where(x => x.NextRunAt is null || x.NextRunAt <= now)
                    .ToList();
            }

            foreach (var schedule in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (schedule.NextRunAt is null)
                {
                    // Sem data ainda (criado por fora da tela): só agenda.
                    await Record(schedule.ID, null, schedule.LastSuccess, schedule.LastResult, advance: true, now);
                    continue;
                }
                var (success, message) = await Deliver(schedule, now);
                await Record(schedule.ID, now, success, message, advance: true, now);
            }
            return due.Count(x => x.NextRunAt is not null);
        }
        finally
        {
            _runLock.Release();
        }
    }

    private async Task Record(string scheduleId, DateTimeOffset? ranAt, bool success, string? message, bool advance, DateTimeOffset? now = null)
    {
        using var db = _dbFactory.GetContext();
        var schedule = await db.ReportSchedules.FirstOrDefaultAsync(x => x.ID == scheduleId);
        if (schedule is null)
        {
            return;
        }
        if (ranAt is not null)
        {
            schedule.LastRunAt = ranAt;
            schedule.LastSuccess = success;
            schedule.LastResult = message is { Length: > 500 } ? message[..500] : message;
        }
        if (advance)
        {
            schedule.NextRunAt = ReportScheduleRules.NextRun(schedule, now ?? DateTimeOffset.Now);
        }
        await db.SaveChangesAsync();
    }

    private async Task<(bool Success, string Message)> Deliver(ReportSchedule schedule, DateTimeOffset now)
    {
        ReportTable table;
        try
        {
            table = await Build(schedule, now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not build report {schedule}.", schedule.Name);
            return (false, "Não foi possível montar o relatório: " + ex.Message);
        }

        var results = new List<string>();
        var ok = true;
        var emails = MonitorLogic.SplitEmails(schedule.EmailTo);
        if (emails.Count > 0)
        {
            var html = ReportBuilder.TableHtml(table.Title, table.Subtitle, table.Columns, table.Rows.Take(500).Select(x => (IReadOnlyList<string?>)x)) +
                       (table.Rows.Count > 500 ? $"<p style=\"font-family:sans-serif;color:#64748b\">Mostrando 500 de {table.Rows.Count} linhas. A lista completa está no anexo.</p>" : "");
            var csv = ReportBuilder.Csv(table.Columns, table.Rows.Select(x => (IReadOnlyList<string?>)x));
            var file = $"{Slug(schedule.Name)}-{now:yyyy-MM-dd}.csv";
            var sent = 0;
            using var scope = _scopeFactory.CreateScope();
            var sender = scope.ServiceProvider.GetRequiredService<IEmailSenderEx>();
            foreach (var email in emails)
            {
                if (await sender.SendEmailAsync(email, $"[Remotely] {schedule.Name}", html, [new EmailAttachment(file, "text/csv", csv)]))
                {
                    sent++;
                }
            }
            ok &= sent == emails.Count;
            results.Add(sent == emails.Count ? $"e-mail para {sent}" : $"e-mail: {sent} de {emails.Count} enviados");
        }

        if (!string.IsNullOrWhiteSpace(schedule.WebhookUrl))
        {
            var (webhookOk, webhookMessage) = await PostWebhook(schedule, table, now);
            ok &= webhookOk;
            results.Add(webhookMessage);
        }

        var message = $"{table.Rows.Count} linha(s) · " + string.Join(" · ", results);
        _logger.LogInformation("Report {schedule} delivered. Success: {success}. {message}", schedule.Name, ok, message);
        return (ok, message);
    }

    private async Task<(bool, string)> PostWebhook(ReportSchedule schedule, ReportTable table, DateTimeOffset now)
    {
        var payload = new ReportWebhookPayload
        {
            ScheduleId = schedule.ID,
            Name = schedule.Name,
            Kind = schedule.Kind,
            GeneratedAt = now,
            PeriodStart = ReportKinds.UsesPeriod(schedule.Kind) ? ReportScheduleRules.PeriodStart(schedule, now) : null,
            PeriodEnd = ReportKinds.UsesPeriod(schedule.Kind) ? now : null,
            Columns = table.Columns,
            Rows = table.Rows.ToArray()
        };
        var body = JsonSerializer.Serialize(payload, _json);
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(20);
            using var request = new HttpRequestMessage(HttpMethod.Post, schedule.WebhookUrl!.Trim());
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            request.Headers.TryAddWithoutValidation(MonitorLogic.EventHeader, "report");
            if (!string.IsNullOrWhiteSpace(schedule.WebhookSecret))
            {
                request.Headers.TryAddWithoutValidation(MonitorLogic.SignatureHeader, MonitorLogic.Sign(schedule.WebhookSecret, body));
            }
            using var response = await client.SendAsync(request);
            return response.IsSuccessStatusCode
                ? (true, "webhook enviado")
                : (false, $"webhook respondeu {(int)response.StatusCode}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Report webhook {schedule} failed.", schedule.Name);
            return (false, "webhook falhou: " + ex.Message);
        }
    }

    public async Task<ReportTable> Build(ReportSchedule schedule, DateTimeOffset now)
    {
        using var db = _dbFactory.GetContext();
        var devices = (await db.Devices.AsNoTracking()
                .Include(x => x.DeviceGroup)
                .Where(x => x.OrganizationID == schedule.OrganizationID)
                .ToListAsync())
            .Where(x => schedule.DeviceGroupID is null || x.DeviceGroupID == schedule.DeviceGroupID)
            .OrderBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var ids = devices.Select(x => x.ID).ToHashSet();
        var since = ReportScheduleRules.PeriodStart(schedule, now);
        var groupText = schedule.DeviceGroupID is null ? "todos os computadores" : $"grupo {devices.FirstOrDefault()?.DeviceGroup?.Name ?? "(vazio)"}";
        var periodText = ReportKinds.UsesPeriod(schedule.Kind)
            ? $"de {since.ToLocalTime():dd/MM/yyyy HH:mm} a {now.ToLocalTime():dd/MM/yyyy HH:mm} · "
            : string.Empty;
        string Subtitle(int rows) => $"{periodText}{groupText} · {rows} linha(s) · gerado em {now.ToLocalTime():dd/MM/yyyy HH:mm}";
        static string Date(DateTimeOffset? value) => value is { } v ? v.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : string.Empty;

        List<string?[]> rows;
        string[] columns;
        switch (schedule.Kind)
        {
            case ReportKinds.Compliance:
            {
                var records = await db.DeviceCompliance.AsNoTracking()
                    .Where(x => x.OrganizationID == schedule.OrganizationID)
                    .ToDictionaryAsync(x => x.DeviceID);
                columns = ["Computador", "Grupo", "Nota", "Situação", "Fora do padrão", "Com atenção", "Verificado em"];
                rows = devices
                    .Select(d =>
                    {
                        records.TryGetValue(d.ID, out var record);
                        var report = record is null ? null : ComplianceService.Read(record.Report);
                        string Items(string status) => report is null ? string.Empty :
                            string.Join("; ", report.Checks.Where(c => c.Status == status).Select(c => c.Label));
                        return new string?[]
                        {
                            d.DeviceName, d.DeviceGroup?.Name,
                            record?.Score.ToString(PtBr) ?? string.Empty,
                            record is null ? "Sem relatório" : ComplianceStatuses.Label(record.Overall),
                            Items(ComplianceStatuses.Fail), Items(ComplianceStatuses.Warning),
                            Date(record?.CollectedAt)
                        };
                    })
                    .OrderBy(x => x[2] is { Length: > 0 } score ? int.Parse(score, PtBr) : 101)
                    .ToList();
                break;
            }
            case ReportKinds.Sessions:
            {
                columns = ["Início", "Fim", "Duração (min)", "Computador", "Técnico", "Login", "Modo", "Só ver", "Chamado"];
                rows = (await db.RemoteControlSessionLogs.AsNoTracking()
                        .Where(x => x.OrganizationID == schedule.OrganizationID)
                        .ToListAsync())
                    .Where(x => x.StartedAt >= since && x.StartedAt <= now && (schedule.DeviceGroupID is null || (x.DeviceID is not null && ids.Contains(x.DeviceID))))
                    .OrderByDescending(x => x.StartedAt)
                    .Select(x => new string?[]
                    {
                        Date(x.StartedAt), Date(x.EndedAt),
                        x.EndedAt is { } end ? Math.Max(0, (int)(end - x.StartedAt).TotalMinutes).ToString(PtBr) : string.Empty,
                        x.DeviceName, x.RequesterName, x.RequesterUserName,
                        x.Mode == "Attended" ? "Assistido" : "Autônomo",
                        x.ViewOnly ? "Sim" : "Não",
                        x.TicketId
                    })
                    .ToList();
                break;
            }
            case ReportKinds.Incidents:
            {
                columns = ["Aberto em", "Resolvido em", "Computador", "Regra", "Tipo", "Gravidade", "O que aconteceu"];
                rows = (await db.MonitorIncidents.AsNoTracking()
                        .Where(x => x.OrganizationID == schedule.OrganizationID && x.OpenedAt != null)
                        .ToListAsync())
                    .Where(x => ids.Contains(x.DeviceID) && (x.OpenedAt >= since || x.ResolvedAt is null || x.ResolvedAt >= since) && x.OpenedAt <= now)
                    .OrderByDescending(x => x.OpenedAt)
                    .Select(x => new string?[]
                    {
                        Date(x.OpenedAt), x.ResolvedAt is null ? "em aberto" : Date(x.ResolvedAt),
                        x.DeviceName, x.RuleName, MonitorKinds.Label(x.Kind), MonitorSeverities.Label(x.Severity), x.Message
                    })
                    .ToList();
                break;
            }
            case ReportKinds.Terms:
            {
                columns = ["Data", "Usuário", "Computador", "Versão do termo"];
                rows = (await db.TermsAcceptances.AsNoTracking()
                        .Where(x => x.OrganizationID == schedule.OrganizationID)
                        .ToListAsync())
                    .Where(x => ids.Contains(x.DeviceID) && x.AcceptedAt >= since && x.AcceptedAt <= now)
                    .OrderByDescending(x => x.AcceptedAt)
                    .Select(x => new string?[] { Date(x.AcceptedAt), x.UserName, x.DeviceName, x.Version.ToString(PtBr) })
                    .ToList();
                break;
            }
            default:
            {
                columns =
                [
                    "Nome", "Apelido", "Usuário", "Grupo", "Status", "Última conexão", "Número de série", "Tipo", "Fabricante",
                    "Modelo", "Sistema operacional", "Processador", "Memória (GB)", "Disco (GB)", "Nº de inventário", "Localização", "IP público", "Versão do agente"
                ];
                rows = devices
                    .Select(d => new string?[]
                    {
                        d.DeviceName, d.Alias, d.CurrentUser, d.DeviceGroup?.Name,
                        d.IsOnline ? "Online" : "Offline", Date(d.LastOnline == default ? null : d.LastOnline),
                        d.SerialNumber, d.DeviceType, d.Manufacturer, d.Model, d.OSDescription, d.ProcessorName,
                        d.TotalMemory > 0 ? d.TotalMemory.ToString("0.#", PtBr) : string.Empty,
                        d.TotalStorage > 0 ? d.TotalStorage.ToString("0", PtBr) : string.Empty,
                        d.AssetTag, d.Location, d.PublicIP, d.AgentVersion
                    })
                    .ToList();
                break;
            }
        }

        if (rows.Count > MaxRows)
        {
            rows = rows.Take(MaxRows).ToList();
        }
        return new ReportTable(schedule.Name.Length > 0 ? schedule.Name : ReportKinds.Label(schedule.Kind), Subtitle(rows.Count), columns, rows);
    }

    private static string Slug(string text)
    {
        var clean = new string(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')
            .ToArray());
        while (clean.Contains("--"))
        {
            clean = clean.Replace("--", "-");
        }
        clean = clean.Trim('-');
        return clean.Length == 0 ? "relatorio" : clean;
    }
}

/// <summary>Envia os relatórios agendados na hora certa.</summary>
public class ReportScheduleWorker : BackgroundService
{
    private readonly IReportScheduleService _reports;
    private readonly ILogger<ReportScheduleWorker> _logger;

    public ReportScheduleWorker(IReportScheduleService reports, ILogger<ReportScheduleWorker> logger)
    {
        _reports = reports;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                try
                {
                    await _reports.RunDue(DateTimeOffset.Now, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Error while sending scheduled reports.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}
