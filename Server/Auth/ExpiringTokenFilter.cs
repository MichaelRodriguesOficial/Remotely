using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Remotely.Server.Services;
using Remotely.Shared;
using Remotely.Shared.Utilities;

namespace Remotely.Server.Auth;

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

        return http.Request.Headers.TryGetValue(AppConstants.ExpiringTokenHeaderName, out var expiringToken) &&
            _expiringTokenService.TryGetExpiration(expiringToken.ToString(), out var expiration) &&
            expiration > Time.Now;
    }
}
