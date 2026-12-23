using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Auth;
using Monitaris.Server.Data;
using Monitaris.Server.Services.Compliance;
using Monitaris.Shared.Models;

namespace Monitaris.Server.API;

/// <summary>Conformidade de segurança: nota, situação e itens fora do padrão de cada computador.</summary>
[ApiController]
[Route("api/compliance")]
[ServiceFilter(typeof(ApiAuthorizationFilter))]
[ApiScope(ApiScopes.DevicesRead)]
public class ComplianceController(IComplianceService compliance, IAppDbFactory dbFactory) : ControllerBase
{
    /// <summary>Resumo por computador.</summary>
    /// <param name="Overall">"ok", "warn", "fail" ou "unknown".</param>
    /// <param name="Failing">Itens fora do padrão (rótulos).</param>
    /// <param name="Warnings">Itens com atenção (rótulos).</param>
    public sealed record ComplianceSummary(
        string DeviceId,
        string DeviceName,
        int Score,
        string Overall,
        DateTimeOffset CollectedAt,
        List<string> Failing,
        List<string> Warnings);

    /// <summary>Resumo de todos os computadores que já foram verificados.</summary>
    /// <param name="status">Só os com esta situação: "fail", "warn" ou "ok".</param>
    [HttpGet]
    public async Task<ActionResult<List<ComplianceSummary>>> Get([FromQuery] string? status)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }

        var records = await compliance.GetRecords(orgId);
        using var db = dbFactory.GetContext();
        var names = await db.Devices.AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .ToDictionaryAsync(x => x.ID, x => x.Alias ?? x.DeviceName ?? x.ID);

        return records.Values
            .Where(x => string.IsNullOrWhiteSpace(status) || string.Equals(x.Overall, status, StringComparison.OrdinalIgnoreCase))
            .Select(record =>
            {
                var report = ComplianceService.Read(record.Report);
                var checks = report?.Checks ?? [];
                return new ComplianceSummary(
                    record.DeviceID,
                    names.GetValueOrDefault(record.DeviceID, record.DeviceID),
                    record.Score,
                    record.Overall,
                    record.CollectedAt,
                    checks.Where(x => x.Status == ComplianceStatuses.Fail).Select(x => x.Label).ToList(),
                    checks.Where(x => x.Status == ComplianceStatuses.Warning).Select(x => x.Label).ToList());
            })
            .OrderBy(x => x.Score)
            .ThenBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Relatório completo de um computador (sem as senhas de recuperação do BitLocker).</summary>
    [HttpGet("{deviceId}")]
    public async Task<ActionResult<DeviceComplianceReport>> GetDevice(string deviceId)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        var report = await compliance.GetReport(orgId, deviceId);
        if (report is null)
        {
            return NotFound();
        }
        foreach (var key in report.Volumes.SelectMany(x => x.RecoveryKeys))
        {
            key.Password = null;
        }
        return report;
    }
}
