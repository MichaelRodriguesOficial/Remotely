using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;

namespace Monitaris.Server.API;

/// <summary>Quem está chamando a API, para registros e para o autor do que for criado.</summary>
internal static class ApiCallerInfo
{
    /// <summary>"API: nome da chave" ou o usuário logado no painel.</summary>
    public static string Name(ControllerBase controller)
    {
        if (controller.HttpContext.TryGetApiToken(out var token))
        {
            return "API: " + (string.IsNullOrWhiteSpace(token.Name) ? token.ID : token.Name);
        }
        return controller.User.Identity?.Name ?? "API";
    }

    /// <summary>Usuário dono da ação: o logado, ou quem criou a chave.</summary>
    public static string? UserName(ControllerBase controller)
    {
        if (controller.User.Identity?.IsAuthenticated == true)
        {
            return controller.User.Identity.Name;
        }
        return controller.HttpContext.TryGetApiToken(out var token) ? token.CreatedBy : null;
    }

    public static ObjectResult Problem(ControllerBase controller, int status, string message) =>
        controller.StatusCode(status, new { error = message });
}
