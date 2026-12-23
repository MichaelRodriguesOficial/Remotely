using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Services.Monitoring;
using Monitaris.Shared.Models;

namespace Monitaris.Server.API;

/// <summary>Incidentes do Monitoramento (disco cheio, offline, serviço parado, programa proibido...).</summary>
[ApiController]
[Route("api/monitoring")]
[ServiceFilter(typeof(ApiAuthorizationFilter))]
[ApiScope(ApiScopes.DevicesRead)]
public class MonitoringController(IMonitoringService monitoring) : ControllerBase
{
    /// <summary>Incidente do monitoramento.</summary>
    /// <param name="Open">Ainda aberto (não resolvido).</param>
    public sealed record IncidentInfo(
        string Id,
        string RuleName,
        string Kind,
        string Severity,
        string DeviceId,
        string? DeviceName,
        string Message,
        double? Value,
        bool Open,
        DateTimeOffset StartedAt,
        DateTimeOffset? ResolvedAt,
        DateTimeOffset? AcknowledgedAt,
        string? AcknowledgedBy);

    /// <summary>Incidentes abertos e os resolvidos nos últimos dias.</summary>
    /// <param name="openOnly">Só os abertos.</param>
    /// <param name="days">Resolvidos nos últimos N dias (1 a 90, padrão 14).</param>
    [HttpGet("incidents")]
    public async Task<ActionResult<List<IncidentInfo>>> GetIncidents([FromQuery] bool openOnly = false, [FromQuery] int days = 14)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        var incidents = await monitoring.GetIncidents(orgId, Math.Clamp(days, 1, 90));
        return incidents
            .Where(x => !openOnly || x.ResolvedAt is null)
            .Select(x => new IncidentInfo(
                x.ID, x.RuleName, x.Kind, x.Severity, x.DeviceID, x.DeviceName, x.Message, x.Value,
                x.ResolvedAt is null, x.OpenedAt ?? x.StartedAt, x.ResolvedAt, x.AcknowledgedAt, x.AcknowledgedBy))
            .ToList();
    }

    /// <summary>Marca o incidente como visto (para de repetir o aviso).</summary>
    [HttpPost("incidents/{id}/acknowledge")]
    [ApiScope(ApiScopes.DevicesWrite)]
    public async Task<IActionResult> Acknowledge(string id)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        var result = await monitoring.Acknowledge(orgId, id, ApiCallerInfo.Name(this));
        return result.IsSuccess ? NoContent() : ApiCallerInfo.Problem(this, StatusCodes.Status404NotFound, result.Reason);
    }
}
