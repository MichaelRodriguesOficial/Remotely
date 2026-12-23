using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Monitaris.Server.Services;
using Monitaris.Shared;
using Monitaris.Shared.Utilities;

namespace Monitaris.Server.Auth;

/// <summary>
/// Admits any signed-in user, a valid API key, or an unexpired token.
/// A token alone carries no organization.
/// </summary>
public class ExpiringTokenFilter(
    IExpiringTokenService _expiringTokenService,
    IDataService _dataService,
    ILogger<ExpiringTokenFilter> _logger) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        try
        {
            if (!await Authorize(context.HttpContext))
            {
                context.Result = new UnauthorizedResult();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while authorizing expiring token.");
            context.Result = new UnauthorizedResult();
        }
    }

    private async Task<bool> Authorize(HttpContext http)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            var userResult = await _dataService.GetUserByName($"{http.User.Identity.Name}");
            if (!userResult.IsSuccess)
            {
                return false;
            }
            http.SetOrganizationId(userResult.Value.OrganizationID);
            return true;
        }

        var keyOrganization = await ApiCaller.GetApiKeyOrganization(http, _dataService);
        if (!string.IsNullOrWhiteSpace(keyOrganization))
        {
            http.SetOrganizationId(keyOrganization);
            return true;
        }

        if (http.Request.Headers.TryGetValue(AppConstants.ExpiringTokenHeaderName, out var expiringToken) &&
            _expiringTokenService.TryGetToken(expiringToken.ToString(), out var token) &&
            token.Expiration > Time.Now)
        {
            // Os computadores que receberam a ordem junto com o token: só eles falam por ele.
            http.Items[TokenDevicesKey] = token.DeviceIds;
            return true;
        }

        return false;
    }

    public const string TokenDevicesKey = "ExpiringTokenDevices";

    /// <summary>
    /// Computadores a que o token desta requisição pertence. Null quando a requisição veio de um usuário
    /// ou chave de API (aí vale a organização), ou quando o token não tem computador definido.
    /// </summary>
    public static IReadOnlySet<string>? GetTokenDevices(HttpContext http) =>
        http.Items.TryGetValue(TokenDevicesKey, out var value) ? value as IReadOnlySet<string> : null;

    /// <summary>A requisição veio só com token (agente), sem usuário nem chave de API.</summary>
    public static bool IsTokenOnly(HttpContext http) => http.Items.ContainsKey(TokenDevicesKey);

    /// <summary>Organização dos computadores do token (a primeira encontrada), para requisições só com token.</summary>
    public static async Task<string?> GetTokenOrganization(HttpContext http, IDataService dataService)
    {
        if (GetTokenDevices(http) is not { } devices)
        {
            return null;
        }
        foreach (var deviceId in devices)
        {
            if (await dataService.GetDevice(deviceId) is { IsSuccess: true } device)
            {
                return device.Value.OrganizationID;
            }
        }
        return null;
    }

    /// <summary>
    /// O chamador pode ver algo da organização <paramref name="organizationId"/>: usuário e chave de API,
    /// só a própria; agente (token), só a organização dos computadores a que o token foi entregue.
    /// </summary>
    public static async Task<bool> CanAccessOrganization(HttpContext http, IDataService dataService, string? organizationId)
    {
        if (http.TryGetOrganizationId(out var callerOrg))
        {
            return string.Equals(callerOrg, organizationId, StringComparison.OrdinalIgnoreCase);
        }
        if (IsTokenOnly(http))
        {
            var tokenOrg = await GetTokenOrganization(http, dataService);
            return tokenOrg is not null && string.Equals(tokenOrg, organizationId, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
}
