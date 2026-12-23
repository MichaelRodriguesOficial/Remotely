using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Monitaris.Server.Services;

namespace Monitaris.Server.Auth;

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

            // Chave de API: confere as permissões pedidas pelo endpoint. A sessão do painel (administrador) pode tudo.
            if (context.HttpContext.TryGetApiToken(out var token))
            {
                // O do método vale mais que o da classe (vem depois nos metadados).
                var required = context.ActionDescriptor.EndpointMetadata
                    .OfType<ApiScopeAttribute>()
                    .LastOrDefault()?.Scopes ?? [];
                if (!Monitaris.Shared.Models.ApiScopes.Allows(token.Scopes, required))
                {
                    _logger.LogWarning("API key {keyId} lacks scope {scopes} for {path}.", token.ID, string.Join("|", required), context.HttpContext.Request.Path);
                    context.Result = new ObjectResult(new
                    {
                        error = "A chave não tem permissão para esta operação.",
                        requiredScopes = required
                    })
                    { StatusCode = StatusCodes.Status403Forbidden };
                }
            }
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
