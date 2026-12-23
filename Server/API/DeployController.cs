using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Deploy;
using Monitaris.Shared.Models;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Deploy;

namespace Monitaris.Server.API;

/// <summary>Deploy: pacotes da biblioteca, distribuições e o andamento em cada computador.</summary>
[ApiController]
[Route("api/deploy")]
[ServiceFilter(typeof(ApiAuthorizationFilter))]
[ApiScope(ApiScopes.DevicesRead)]
public class DeployController(IDeployService deploy, IDeployDispatcher dispatcher, IDataService dataService) : ControllerBase
{
    public sealed record PackageInfo(string Id, string Name, string? Version, string? Description, string Platform, DateTimeOffset UpdatedAt);

    /// <summary>Distribuição com a contagem por situação.</summary>
    public sealed record JobInfo(
        string Id,
        string Name,
        string Kind,
        string Operation,
        string Status,
        string? PackageId,
        DateTimeOffset CreatedAt,
        string? CreatedBy,
        int Total,
        int Succeeded,
        int Failed,
        int InProgress,
        int Waiting);

    public sealed record TargetInfo(string Id, string DeviceId, string? DeviceName, string Status, int Attempts, string? Message, DateTimeOffset? FinishedAt);

    public sealed record JobDetails(JobInfo Job, List<TargetInfo> Targets);

    /// <summary>Pedido de distribuição. Informe <c>PackageId</c> ou <c>ScriptId</c>, e computadores e/ou grupos.</summary>
    public sealed class SendRequest
    {
        /// <summary>Pacote da biblioteca (ver GET /api/deploy/packages).</summary>
        public string? PackageId { get; set; }

        /// <summary>Script da biblioteca do Deploy. Roda em nome de quem criou a chave de API.</summary>
        public Guid? ScriptId { get; set; }

        /// <summary>"install" (padrão) ou "uninstall" (só pacotes).</summary>
        public string Operation { get; set; } = DeployOperations.Install;

        public List<string> DeviceIds { get; set; } = [];
        public List<string> GroupIds { get; set; } = [];

        /// <summary>Nome na Atividade do Deploy (opcional).</summary>
        public string? Name { get; set; }
    }

    /// <summary>Pacotes da biblioteca.</summary>
    [HttpGet("packages")]
    public async Task<ActionResult<List<PackageInfo>>> GetPackages()
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        return (await deploy.GetPackages(orgId))
            .Select(x => new PackageInfo(x.ID, x.Name, x.Version, x.Description, x.Platform, x.UpdatedAt))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Distribuições mais recentes.</summary>
    /// <param name="take">Quantas (1 a 200, padrão 50).</param>
    [HttpGet("jobs")]
    public async Task<ActionResult<List<JobInfo>>> GetJobs([FromQuery] int take = 50)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        return (await deploy.GetJobs(orgId, Math.Clamp(take, 1, 200))).Select(ToInfo).ToList();
    }

    /// <summary>Uma distribuição, com a situação em cada computador.</summary>
    [HttpGet("jobs/{id}")]
    public async Task<ActionResult<JobDetails>> GetJob(string id)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        var job = await deploy.GetJob(orgId, id);
        if (job is null)
        {
            return NotFound();
        }
        var targets = await deploy.GetTargets(orgId, id);
        return new JobDetails(ToInfo(job), targets
            .Select(x => new TargetInfo(x.ID, x.DeviceID, x.DeviceName, x.Status, x.Attempts, x.Message, x.FinishedAt))
            .ToList());
    }

    /// <summary>Manda um pacote ou script agora. Os computadores online recebem em instantes; os offline, quando conectarem.</summary>
    [HttpPost("jobs")]
    [ApiScope(ApiScopes.ScriptsRun)]
    public async Task<ActionResult<JobInfo>> Send([FromBody] SendRequest body)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        if (string.IsNullOrWhiteSpace(body.PackageId) == (body.ScriptId is null))
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, "Informe PackageId ou ScriptId (um dos dois).");
        }
        if (body.DeviceIds.Count == 0 && body.GroupIds.Count == 0)
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, "Informe DeviceIds e/ou GroupIds.");
        }
        if (!DeployOperations.All.Contains(body.Operation))
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, "Operation deve ser \"install\" ou \"uninstall\".");
        }

        // Scripts rodam em nome de uma pessoa: a logada ou quem criou a chave (precisa ainda ser da organização).
        MonitarisUser? user = null;
        if (ApiCallerInfo.UserName(this) is { } userName)
        {
            var userResult = await dataService.GetUserByName(userName);
            if (userResult.IsSuccess && userResult.Value.OrganizationID == orgId)
            {
                user = userResult.Value;
            }
        }
        if (body.ScriptId is not null && user is null)
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest,
                "Esta chave não tem um usuário dono para rodar scripts. Crie uma chave nova em Chaves de API.");
        }

        var request = new DeployJobRequest
        {
            Kind = body.ScriptId is null ? DeployJobKinds.Package : DeployJobKinds.Script,
            PackageId = body.PackageId,
            ScriptId = body.ScriptId,
            Operation = body.Operation,
            Name = string.IsNullOrWhiteSpace(body.Name) ? null : body.Name.Trim(),
            Targets = new DeployTargets
            {
                DeviceIds = body.DeviceIds.Distinct().ToList(),
                GroupIds = body.GroupIds.Distinct().ToList()
            },
            CreatedByOverride = ApiCallerInfo.Name(this)
        };

        var result = await deploy.CreateJob(orgId, request, user);
        if (!result.IsSuccess)
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, result.Reason);
        }
        dispatcher.Kick();
        var summary = await deploy.GetJob(orgId, result.Value.ID);
        return summary is null ? Ok(new { id = result.Value.ID }) : ToInfo(summary);
    }

    /// <summary>Cancela a distribuição: quem não começou não recebe mais; quem está rodando é interrompido.</summary>
    [HttpPost("jobs/{id}/cancel")]
    [ApiScope(ApiScopes.ScriptsRun)]
    public async Task<IActionResult> Cancel(string id)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        if (await deploy.GetJob(orgId, id) is null)
        {
            return NotFound();
        }
        foreach (var (deviceId, targetId) in await deploy.CancelTargets(orgId, id, null))
        {
            await dispatcher.CancelOnAgent(deviceId, targetId);
        }
        var result = await deploy.SetJobStatus(orgId, id, DeployJobStatuses.Canceled);
        return result.IsSuccess ? NoContent() : ApiCallerInfo.Problem(this, StatusCodes.Status409Conflict, result.Reason);
    }

    private static JobInfo ToInfo(DeployJobSummary summary) => new(
        summary.Job.ID,
        summary.Job.Name,
        summary.Job.Kind,
        summary.Job.Operation,
        summary.Job.Status,
        string.IsNullOrEmpty(summary.Job.PackageID) ? null : summary.Job.PackageID,
        summary.Job.CreatedAt,
        summary.Job.CreatedBy,
        summary.Total,
        summary.Ok,
        summary.Failed,
        summary.InProgress,
        summary.Waiting);
}
