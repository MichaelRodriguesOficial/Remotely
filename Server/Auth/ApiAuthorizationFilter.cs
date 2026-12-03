using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Remotely.Server.Services;

namespace Remotely.Server.Auth;

/// <summary>
/// Admits administrators who satisfy the 2FA rule, or a valid API key.
/// </summary>
public class ApiAuthorizationFilter(
    IDataService _dataService,
    ILogger<ApiAuthorizationFilter> _logger) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        try
        {
            var organizationId = await GetOrganizationId(context.HttpContext);
            if (string.IsNullOrWhiteSpace(organizationId))
            {
                context.Result = new UnauthorizedResult();
                return;
            }
            context.HttpContext.SetOrganizationId(organizationId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while authorizing API key.");
            context.Result = new UnauthorizedResult();
        }
    }

    private async Task<string?> GetOrganizationId(HttpContext http)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            var userResult = await _dataService.GetUserByName($"{http.User.Identity.Name}");
            var settings = await _dataService.GetSettings();
            if (userResult.IsSuccess &&
                userResult.Value.IsAdministrator &&
                TwoFactorRequiredHandler.IsSatisfiedBy(settings, userResult.Value))
            {
                return userResult.Value.OrganizationID;
            }
        }

        return await ApiCaller.GetApiKeyOrganization(http, _dataService);
    }
}
