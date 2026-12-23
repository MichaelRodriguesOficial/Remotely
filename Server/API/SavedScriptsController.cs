using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Extensions;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.API;

// Uso interno (agente, cliente de suporte): fora da documentação da API.
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/[controller]")]
[ApiController]
public class SavedScriptsController : ControllerBase
{
    private readonly IDataService _dataService;

    public SavedScriptsController(IDataService dataService)
    {
        _dataService = dataService;
    }

    [ServiceFilter(typeof(ExpiringTokenFilter))]
    [HttpGet("{scriptId}")]
    public async Task<ActionResult<SavedScript>> GetScript(Guid scriptId)
    {
        var result =  await _dataService.GetSavedScript(scriptId);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        // Logged-in users and API keys may only read scripts from their own organization.
        // Agents authenticate with an expiring token and have no organization header.
        if (HttpContext.TryGetOrganizationId(out var orgId) &&
            result.Value.OrganizationID != orgId)
        {
            return NotFound();
        }

        // Agente: só scripts da organização dos computadores a que o token foi entregue.
        if (Monitaris.Server.Auth.ExpiringTokenFilter.IsTokenOnly(HttpContext))
        {
            var devices = Monitaris.Server.Auth.ExpiringTokenFilter.GetTokenDevices(HttpContext);
            if (devices is null)
            {
                return NotFound();
            }
            var sameOrg = false;
            foreach (var deviceId in devices)
            {
                if (await _dataService.GetDevice(deviceId) is { IsSuccess: true } device &&
                    device.Value.OrganizationID == result.Value.OrganizationID)
                {
                    sameOrg = true;
                    break;
                }
            }
            if (!sameOrg)
            {
                return NotFound();
            }
        }

        return result.Value;
    }
}
