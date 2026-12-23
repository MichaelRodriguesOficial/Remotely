using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services.Audit;

/// <summary>Registro de quem mudou o quê (aba Atividade da Organização). Falhar ao registrar nunca impede a ação.</summary>
public interface IAuditLog
{
    Task Record(string? organizationId, string? userName, string area, string action, string? target = null, string? details = null, bool success = true);

    Task<List<OrganizationAuditEntry>> Query(string organizationId, string? area, string? search, DateTimeOffset since, int take = 500);
}

public class AuditLog : IAuditLog
{
    /// <summary>Quanto tempo a atividade fica guardada.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(365);

    private static DateTimeOffset _lastPrune;
    private readonly IAppDbFactory _dbFactory;
    private readonly ILogger<AuditLog> _logger;

    public AuditLog(IAppDbFactory dbFactory, ILogger<AuditLog> logger)
    {
        _dbFactory = dbFactory;
        _logger = logger;
    }

    public async Task Record(string? organizationId, string? userName, string area, string action, string? target = null, string? details = null, bool success = true)
    {
        try
        {
            using var db = _dbFactory.GetContext();
            db.OrganizationAuditEntries.Add(new OrganizationAuditEntry
            {
                OrganizationID = string.IsNullOrWhiteSpace(organizationId) ? null : organizationId,
                UserName = Cut(userName, 256) ?? "(sistema)",
                Area = Cut(area, 30) ?? string.Empty,
                Action = Cut(action, 200) ?? string.Empty,
                Target = Cut(target, 256),
                Details = Cut(details, 1000),
                Success = success
            });
            await db.SaveChangesAsync();
            await PruneOncePerDay(db);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record audit entry {area}/{action}.", area, action);
        }
    }

    public async Task<List<OrganizationAuditEntry>> Query(string organizationId, string? area, string? search, DateTimeOffset since, int take = 500)
    {
        using var db = _dbFactory.GetContext();
        // A configuração do servidor vale para todos: aparece junto com a da organização.
        var query = db.OrganizationAuditEntries
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId || x.OrganizationID == null);
        if (!string.IsNullOrWhiteSpace(area))
        {
            query = query.Where(x => x.Area == area);
        }

        // SQLite guarda a data como texto: filtra e ordena em memória (a tabela é pequena e podada).
        var rows = await query.ToListAsync();
        var term = search?.Trim();
        return rows
            .Where(x => x.Timestamp >= since)
            .Where(x => string.IsNullOrEmpty(term) ||
                x.UserName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Action.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (x.Target?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (x.Details?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderByDescending(x => x.Timestamp)
            .Take(take)
            .ToList();
    }

    private static string? Cut(string? value, int max)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > max ? trimmed[..max] : trimmed;
    }

    private async Task PruneOncePerDay(AppDb db)
    {
        var now = DateTimeOffset.Now;
        if (now - _lastPrune < TimeSpan.FromDays(1))
        {
            return;
        }
        _lastPrune = now;
        var limit = now - Retention;
        var old = (await db.OrganizationAuditEntries.ToListAsync()).Where(x => x.Timestamp < limit).ToList();
        if (old.Count > 0)
        {
            db.OrganizationAuditEntries.RemoveRange(old);
            await db.SaveChangesAsync();
        }
    }
}
