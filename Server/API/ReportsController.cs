using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Audit;
using Monitaris.Server.Services.Reports;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;

namespace Monitaris.Server.API;

/// <summary>Relatórios (os mesmos dos Relatórios agendados) e a Atividade da organização.</summary>
[ApiController]
[Route("api/reports")]
[ServiceFilter(typeof(ApiAuthorizationFilter))]
[ApiScope(ApiScopes.ReportsRead)]
public class ReportsController(IReportScheduleService reports, IAuditLog auditLog) : ControllerBase
{
    /// <summary>Relatório em tabela.</summary>
    public sealed record ReportResult(string Title, string Subtitle, string[] Columns, List<string?[]> Rows);

    /// <summary>Quem mudou o quê na organização.</summary>
    public sealed record ActivityEntry(DateTimeOffset Timestamp, string UserName, string Area, string Action, string? Target, string? Details, bool Success);

    /// <summary>
    /// Gera um relatório na hora: "inventory" (inventário), "compliance" (conformidade),
    /// "sessions" (acessos remotos) ou "incidents" (incidentes do monitoramento).
    /// </summary>
    /// <param name="kind">inventory, compliance, sessions ou incidents.</param>
    /// <param name="groupId">Só os computadores deste grupo.</param>
    /// <param name="days">Período, para sessions e incidents (1 a 40 dias, padrão 7).</param>
    /// <param name="format">"json" (padrão) ou "csv".</param>
    [HttpGet("{kind}")]
    public async Task<IActionResult> Get(string kind, [FromQuery] string? groupId, [FromQuery] int days = 7, [FromQuery] string format = "json")
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        if (!ReportKinds.All.Contains(kind))
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, "Tipo de relatório desconhecido. Use: " + string.Join(", ", ReportKinds.All) + ".");
        }

        var now = DateTimeOffset.Now;
        var table = await reports.Build(new ReportSchedule
        {
            OrganizationID = orgId,
            Name = ReportKinds.Label(kind),
            Kind = kind,
            Frequency = ReportFrequencies.Daily,
            DeviceGroupID = string.IsNullOrWhiteSpace(groupId) ? null : groupId,
            // O período vai da "última execução" até agora.
            LastRunAt = now.AddDays(-Math.Clamp(days, 1, 40))
        }, now);

        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = ReportBuilder.Csv(table.Columns, table.Rows.Select(x => (IReadOnlyList<string?>)x));
            return File(csv, "text/csv", $"{kind}-{now:yyyy-MM-dd}.csv");
        }
        return Ok(new ReportResult(table.Title, table.Subtitle, table.Columns, table.Rows));
    }

    /// <summary>Atividade da organização (quem mudou o quê), da mais recente para a mais antiga.</summary>
    /// <param name="area">organization, groups, users, profiles, invites, branding, api-keys, server ou devices.</param>
    /// <param name="search">Texto na pessoa, ação, alvo ou detalhes.</param>
    /// <param name="days">Últimos N dias (1 a 365, padrão 30).</param>
    [HttpGet("activity")]
    public async Task<ActionResult<List<ActivityEntry>>> Activity([FromQuery] string? area, [FromQuery] string? search, [FromQuery] int days = 30)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        var entries = await auditLog.Query(orgId, area, search, DateTimeOffset.Now.AddDays(-Math.Clamp(days, 1, 365)), 1000);
        return entries.Select(x => new ActivityEntry(x.Timestamp, x.UserName, x.Area, x.Action, x.Target, x.Details, x.Success)).ToList();
    }
}
