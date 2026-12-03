using System.Diagnostics.CodeAnalysis;
using Remotely.Server.Services;
using Remotely.Shared;

namespace Remotely.Server.Auth;

/// <summary>
/// The organization an API request acts for, as established by
/// <see cref="ApiAuthorizationFilter"/> or <see cref="ExpiringTokenFilter"/>.
/// Kept in <see cref="HttpContext.Items"/> so a client can never supply it.
/// </summary>
public static class ApiCaller
{
    private static readonly object _itemKey = new();

    public static void SetOrganizationId(this HttpContext context, string organizationId)
    {
        context.Items[_itemKey] = organizationId;
    }

    public static bool TryGetOrganizationId(
        this HttpContext context,
        [NotNullWhen(true)] out string? organizationId)
    {
        organizationId = context.Items[_itemKey] as string;
        return !string.IsNullOrWhiteSpace(organizationId);
    }

    /// <summary>
    /// Validates the "keyId:secret" API key header, if present, and returns
    /// the key's organization.
    /// </summary>
    public static async Task<string?> GetApiKeyOrganization(HttpContext context, IDataService dataService)
    {
        if (!context.Request.Headers.TryGetValue(AppConstants.ApiKeyHeaderName, out var headerValue))
        {
            return null;
        }

        var parts = headerValue.ToString().Split(":");
        if (parts.Length < 2)
        {
            return null;
        }

        var keyId = parts[0].Trim();
        var isValid = await dataService.ValidateApiKey(
            keyId,
            parts[1].Trim(),
            context.Request.Path,
            $"{context.Connection.RemoteIpAddress}");

        if (!isValid)
        {
            return null;
        }

        var keyResult = await dataService.GetApiKey(keyId);
        return keyResult.IsSuccess ? keyResult.Value.OrganizationID : null;
    }
}
