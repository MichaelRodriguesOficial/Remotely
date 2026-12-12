using Remotely.Shared.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Auth;
using Remotely.Server.Extensions;
using Remotely.Server.Services;
using Remotely.Shared.Dtos;
using System.Net;
using System.Text;

namespace Remotely.Server.API;

[Route("api/[controller]")]
[ApiController]
public class ScriptResultsController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly IEmailSenderEx _emailSender;
    private readonly ILogger<ScriptResultsController> _logger;

    public ScriptResultsController(
        IDataService dataService, 
        IEmailSenderEx emailSenderEx,
        ILogger<ScriptResultsController> logger)
    {
        _dataService = dataService;
        _emailSender = emailSenderEx;
        _logger = logger;
    }

    [HttpGet]
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Remotely.Shared.Models.ApiScopes.ReportsRead)]
    public ActionResult DownloadAll()
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }

        var commandResults = _dataService.GetAllCommandResults(orgId);
        var content = System.Text.Json.JsonSerializer.Serialize(commandResults);
        return File(Encoding.UTF8.GetBytes(content), "application/octet-stream", "ScriptHistory.json");       
    }

    [HttpGet("{scriptId}")]
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Remotely.Shared.Models.ApiScopes.ReportsRead)]
    public async Task<ActionResult> DownloadResults(string scriptId)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }

        // Previously this serialized the un-awaited Task instead of the result.
        var commandResult = await _dataService.GetScriptResult(scriptId, orgId);
        if (!commandResult.IsSuccess)
        {
            return NotFound();
        }

        var content = System.Text.Json.JsonSerializer.Serialize(commandResult.Value);
        return File(Encoding.UTF8.GetBytes(content), "application/octet-stream", "ScriptResults.json");
    }


    [HttpPost]
    [ApiExplorerSettings(IgnoreApi = true)]
    [ServiceFilter(typeof(ExpiringTokenFilter))]
    public async Task<ActionResult<ScriptResultResponse>> Post([FromBody] ScriptResultDto result)
    {
        // Quem envia só fala pelos seus computadores: o agente, pelos computadores a que o token foi
        // entregue; usuário ou chave de API, pelos computadores da própria organização.
        if (result is null || string.IsNullOrWhiteSpace(result.DeviceID))
        {
            return BadRequest();
        }
        if (Remotely.Server.Auth.ExpiringTokenFilter.IsTokenOnly(HttpContext))
        {
            var allowed = Remotely.Server.Auth.ExpiringTokenFilter.GetTokenDevices(HttpContext);
            if (allowed is null || !allowed.Contains(result.DeviceID))
            {
                _logger.LogWarning("Script result for {deviceId} rejected: the token was not issued to that device.", result.DeviceID);
                return Unauthorized();
            }
        }
        else if (!HttpContext.TryGetOrganizationId(out var callerOrg) ||
            await _dataService.GetDevice(result.DeviceID) is not { IsSuccess: true } callerDevice ||
            callerDevice.Value.OrganizationID != callerOrg)
        {
            return Unauthorized();
        }

        var scriptResult = await _dataService.AddScriptResult(result);

        if (!scriptResult.IsSuccess)
        {
            _logger.LogResult(scriptResult);
            return BadRequest();
        }

        var errorOut = result.ErrorOutput ?? Array.Empty<string>();

        if (result.HadErrors && result.SavedScriptId.HasValue)
        {
            var savedScriptResult = await _dataService.GetSavedScript(result.SavedScriptId.Value);
            if (!savedScriptResult.IsSuccess)
            {
                return NotFound();
            }

            var savedScript = savedScriptResult.Value;
            // Alerta e e-mail só para um script da mesma organização do computador.
            if (savedScript.OrganizationID != scriptResult.Value.OrganizationID)
            {
                return BadRequest();
            }
            if (savedScript.GenerateAlertOnError)
            {
                await _dataService.AddAlert(result.DeviceID,
                    savedScript.OrganizationID,
                    $"O script \"{savedScript.Name}\" deu erro.",
                    string.Join("\n", errorOut));
            }

            if (savedScript.SendEmailOnError)
            {
                var deviceResult = await _dataService.GetDevice(result.DeviceID);

                if (!deviceResult.IsSuccess)
                {
                    return NotFound();
                }

                var device = deviceResult.Value;
                var groupName = string.IsNullOrWhiteSpace(device.DeviceGroupID)
                    ? null
                    : (await _dataService.GetDeviceGroup(device.DeviceGroupID)) is { IsSuccess: true } group
                        ? group.Value.Name
                        : null;

                if (!string.IsNullOrWhiteSpace(savedScript.SendErrorEmailTo))
                {
                    // All values come from the device or users, so they must be
                    // HTML-encoded to prevent HTML injection in the alert email.
                    static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

                    await _emailSender.SendEmailAsync(savedScript.SendErrorEmailTo,
                        $"Script com erro: {savedScript.Name}",
                        $"O script <b>{Enc(savedScript.Name)}</b> deu erro em <b>{Enc(device.DeviceName)}</b>. <br /><br />" +
                            $"ID do computador: {Enc(device.ID)} <br /> " +
                            $"Nome: {Enc(device.DeviceName)} <br /> " +
                            $"Apelido: {Enc(device.Alias)} <br /> " +
                            $"Grupo: {Enc(groupName)} <br /> " +
                            $"Saída de erro: <br /> <br /> " +
                            $"{string.Join("<br /> <br />", errorOut.Select(Enc))}");
                }
            }
        }

        if (result.ScriptRunId.HasValue)
        {
            await _dataService.AddScriptResultToScriptRun(scriptResult.Value.ID, result.ScriptRunId.Value);
        }

        return new ScriptResultResponse()
        {
            Id = scriptResult.Value.ID
        };
    }
}
