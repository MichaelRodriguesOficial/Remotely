using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Deploy;
using System.Text.Json;

namespace Monitaris.Server.Services.Deploy;

/// <summary>Situação de uma política: soma das implantações que ela mantém.</summary>
public sealed record PolicyStatus(int Jobs, int Total, int Ok, int Failed, int InProgress, int Waiting);

public interface IPolicyService
{
    Task<List<GroupPolicy>> GetPolicies(string organizationId);
    Task<Result<GroupPolicy>> Save(string organizationId, GroupPolicy policy, IReadOnlyCollection<string> groupIds, IReadOnlyCollection<PolicyItem> items, MonitarisUser user);
    Task<Result> Delete(string organizationId, string policyId);
    Task<Result> SetEnabled(string organizationId, string policyId, bool enabled, MonitarisUser user);

    /// <summary>Recria as implantações da política (ex.: depois de mudar um pacote da biblioteca).</summary>
    Task<Result<int>> Reapply(string organizationId, string policyId, MonitarisUser user);

    Task<Dictionary<string, PolicyStatus>> GetStatus(string organizationId);
}

/// <summary>
/// Políticas por grupo. Cada item vira uma implantação "manter aplicado" para os grupos da política:
/// quem entra no grupo recebe, e todos são conferidos de novo a cada N horas.
/// </summary>
public class PolicyService : IPolicyService
{
    private readonly IAppDbFactory _dbFactory;
    private readonly IDeployService _deployService;
    private readonly IDeployDispatcher _dispatcher;
    private readonly ILogger<PolicyService> _logger;

    public PolicyService(IAppDbFactory dbFactory, IDeployService deployService, IDeployDispatcher dispatcher, ILogger<PolicyService> logger)
    {
        _dbFactory = dbFactory;
        _deployService = deployService;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public static List<string> ReadGroups(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json ?? "[]", DeployService.Json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<PolicyItem> ReadItems(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<PolicyItem>>(json ?? "[]", DeployService.Json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public async Task<List<GroupPolicy>> GetPolicies(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.GroupPolicies.AsNoTracking().Where(x => x.OrganizationID == organizationId).ToListAsync())
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<Result<GroupPolicy>> Save(
        string organizationId,
        GroupPolicy policy,
        IReadOnlyCollection<string> groupIds,
        IReadOnlyCollection<PolicyItem> items,
        MonitarisUser user)
    {
        var groups = groupIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        var list = items.ToList();
        var windowStart = string.IsNullOrWhiteSpace(policy.WindowStart) ? null : policy.WindowStart.Trim();
        var windowEnd = string.IsNullOrWhiteSpace(policy.WindowEnd) ? null : policy.WindowEnd.Trim();

        var errors = PolicyRules.Validate(policy.Name, groups, list, policy.ReapplyHours, windowStart, windowEnd);
        if (errors.Count > 0)
        {
            return Result.Fail<GroupPolicy>(errors[0]);
        }

        using var db = _dbFactory.GetContext();
        var orgGroups = await db.DeviceGroups.AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && groups.Contains(x.ID))
            .Select(x => x.ID)
            .ToListAsync();
        if (orgGroups.Count != groups.Count)
        {
            return Result.Fail<GroupPolicy>("Um dos grupos não existe mais.");
        }

        // Confere os itens na biblioteca e atualiza os nomes.
        foreach (var item in list)
        {
            if (item.Kind == DeployJobKinds.Package)
            {
                var package = await db.DeployPackages.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == item.SourceId);
                if (package is null)
                {
                    return Result.Fail<GroupPolicy>($"O pacote \"{item.Name}\" não está mais na biblioteca.");
                }
                var definition = DeployService.ReadDefinition(package.Definition);
                if (DeployRules.Validate(package.Name, package.Platform, definition) is { Count: > 0 } packageErrors)
                {
                    return Result.Fail<GroupPolicy>($"\"{package.Name}\": {packageErrors[0]}");
                }
                if (definition.GetPhase(item.Operation).Actions.Count == 0)
                {
                    return Result.Fail<GroupPolicy>($"\"{package.Name}\" não tem passos de {(item.Operation == DeployOperations.Uninstall ? "desinstalação" : "instalação")}.");
                }
                item.Name = package.Name;
            }
            else
            {
                item.Operation = DeployOperations.Install;
                if (!Guid.TryParse(item.SourceId, out var scriptId))
                {
                    return Result.Fail<GroupPolicy>("Script inválido.");
                }
                var script = await db.SavedScripts.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == scriptId && x.OrganizationID == organizationId && (x.IsPublic || x.CreatorId == user.Id));
                if (script is null)
                {
                    return Result.Fail<GroupPolicy>($"O script \"{item.Name}\" não está mais na biblioteca (ou é particular de outra pessoa).");
                }
                item.Name = script.Name;
            }
        }

        var now = DateTimeOffset.Now;
        var groupsJson = JsonSerializer.Serialize(groups.OrderBy(x => x).ToList(), DeployService.Json);
        var itemsJson = JsonSerializer.Serialize(list, DeployService.Json);

        var existing = string.IsNullOrEmpty(policy.ID)
            ? null
            : await db.GroupPolicies.FirstOrDefaultAsync(x => x.ID == policy.ID && x.OrganizationID == organizationId);

        bool recompile;
        GroupPolicy entity;
        if (existing is null)
        {
            entity = new GroupPolicy
            {
                ID = Guid.NewGuid().ToString(),
                OrganizationID = organizationId,
                CreatedAt = now,
                CreatedBy = user.UserName
            };
            db.GroupPolicies.Add(entity);
            recompile = true;
        }
        else
        {
            entity = existing;
            recompile = existing.GroupIds != groupsJson ||
                existing.Items != itemsJson ||
                existing.ReapplyHours != policy.ReapplyHours ||
                existing.WindowStart != windowStart ||
                existing.WindowEnd != windowEnd ||
                existing.Enabled != policy.Enabled ||
                existing.Name != policy.Name.Trim();
        }

        entity.Name = policy.Name.Trim();
        entity.Description = string.IsNullOrWhiteSpace(policy.Description) ? null : policy.Description.Trim();
        entity.Enabled = policy.Enabled;
        entity.GroupIds = groupsJson;
        entity.Items = itemsJson;
        entity.ReapplyHours = policy.ReapplyHours;
        entity.WindowStart = windowStart;
        entity.WindowEnd = windowEnd;
        entity.UpdatedAt = now;
        entity.UpdatedBy = user.UserName;
        await db.SaveChangesAsync();

        _logger.LogInformation("Policy {name} saved by {user} ({items} item(s), {groups} group(s)).", entity.Name, user.UserName, list.Count, groups.Count);

        if (recompile)
        {
            var compiled = await Compile(entity, user);
            if (!compiled.IsSuccess)
            {
                return Result.Fail<GroupPolicy>("A política foi salva, mas: " + compiled.Reason);
            }
        }
        return Result.Ok(entity);
    }

    public async Task<Result> Delete(string organizationId, string policyId)
    {
        using var db = _dbFactory.GetContext();
        var policy = await db.GroupPolicies.FirstOrDefaultAsync(x => x.ID == policyId && x.OrganizationID == organizationId);
        if (policy is null)
        {
            return Result.Fail("Política não encontrada.");
        }
        await StopJobs(organizationId, policyId);
        db.GroupPolicies.Remove(policy);
        await db.SaveChangesAsync();
        _logger.LogInformation("Policy {name} deleted.", policy.Name);
        return Result.Ok();
    }

    public async Task<Result> SetEnabled(string organizationId, string policyId, bool enabled, MonitarisUser user)
    {
        using var db = _dbFactory.GetContext();
        var policy = await db.GroupPolicies.FirstOrDefaultAsync(x => x.ID == policyId && x.OrganizationID == organizationId);
        if (policy is null)
        {
            return Result.Fail("Política não encontrada.");
        }
        if (policy.Enabled == enabled)
        {
            return Result.Ok();
        }
        policy.Enabled = enabled;
        policy.UpdatedAt = DateTimeOffset.Now;
        policy.UpdatedBy = user.UserName;
        await db.SaveChangesAsync();
        var compiled = await Compile(policy, user);
        return compiled.IsSuccess ? Result.Ok() : Result.Fail(compiled.Reason);
    }

    public async Task<Result<int>> Reapply(string organizationId, string policyId, MonitarisUser user)
    {
        using var db = _dbFactory.GetContext();
        var policy = await db.GroupPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.ID == policyId && x.OrganizationID == organizationId);
        if (policy is null)
        {
            return Result.Fail<int>("Política não encontrada.");
        }
        if (!policy.Enabled)
        {
            return Result.Fail<int>("Ligue a política antes.");
        }
        return await Compile(policy, user);
    }

    public async Task<Dictionary<string, PolicyStatus>> GetStatus(string organizationId)
    {
        var jobs = await _deployService.GetJobs(organizationId, 2000);
        return jobs
            .Where(x => x.Job.PolicyID is not null && x.Job.Status != DeployJobStatuses.Canceled)
            .GroupBy(x => x.Job.PolicyID!)
            .ToDictionary(
                x => x.Key,
                x => new PolicyStatus(
                    x.Count(),
                    x.Sum(j => j.Total),
                    x.Sum(j => j.Ok),
                    x.Sum(j => j.Failed),
                    x.Sum(j => j.InProgress),
                    x.Sum(j => j.Waiting)));
    }

    /// <summary>Para as implantações antigas e, se ligada, cria uma por item. Devolve quantas criou.</summary>
    private async Task<Result<int>> Compile(GroupPolicy policy, MonitarisUser user)
    {
        await StopJobs(policy.OrganizationID, policy.ID);
        if (!policy.Enabled)
        {
            return Result.Ok(0);
        }

        var groups = ReadGroups(policy.GroupIds);
        var created = 0;
        var failures = new List<string>();
        foreach (var item in ReadItems(policy.Items))
        {
            var request = new DeployJobRequest
            {
                Kind = item.Kind,
                PackageId = item.Kind == DeployJobKinds.Package ? item.SourceId : null,
                ScriptId = item.Kind == DeployJobKinds.Script && Guid.TryParse(item.SourceId, out var scriptId) ? scriptId : null,
                Operation = item.Operation,
                Name = PolicyRules.JobName(policy.Name, item),
                Targets = new DeployTargets { GroupIds = groups },
                ReapplyHours = policy.ReapplyHours,
                WindowStart = policy.WindowStart,
                WindowEnd = policy.WindowEnd,
                MaxAttempts = 3,
                RetryMinutes = 60,
                PolicyId = policy.ID
            };
            var result = await _deployService.CreateJob(policy.OrganizationID, request, user);
            if (result.IsSuccess)
            {
                created++;
            }
            else
            {
                failures.Add($"{item.Name}: {result.Reason}");
            }
        }

        _dispatcher.Kick();
        _logger.LogInformation("Policy {name} compiled into {count} deployment(s).", policy.Name, created);
        return failures.Count == 0
            ? Result.Ok(created)
            : Result.Fail<int>(string.Join(" · ", failures));
    }

    private async Task StopJobs(string organizationId, string policyId)
    {
        using var db = _dbFactory.GetContext();
        var jobIds = await db.DeployJobs.AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && x.PolicyID == policyId &&
                x.Status != DeployJobStatuses.Canceled && x.Status != DeployJobStatuses.Finished)
            .Select(x => x.ID)
            .ToListAsync();
        foreach (var jobId in jobIds)
        {
            // Quem está executando termina; quem estava esperando não recebe mais.
            await _deployService.SetJobStatus(organizationId, jobId, DeployJobStatuses.Canceled);
        }
    }
}
