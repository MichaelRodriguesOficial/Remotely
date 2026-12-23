using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Monitaris.Server.Services;

namespace Monitaris.Server.Filters;

/// <summary>
/// A página /Viewer sempre exige um usuário autenticado ou um convite OTP válido.
/// </summary>
internal class ViewerAuthorizationFilter(IOtpProvider _otpProvider) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (IsAuthorized(context))
        {
            return;
        }

        context.Result = new RedirectResult("/Account/Login");
    }

    private bool IsAuthorized(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated == true)
        {
            return true;
        }

        return context.HttpContext.Request.Query.TryGetValue("otp", out var otp) &&
            _otpProvider.Exists($"{otp}");
    }
}
