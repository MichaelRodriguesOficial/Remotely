using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;
using System.Diagnostics.CodeAnalysis;

namespace Monitaris.Server.Components;

[Authorize]
public class AuthComponentBase : MessengerSubscriber
{
    [Inject]
    protected IAuthService AuthService { get; set; } = null!;

    [Inject]
    protected IAccessProfileService AccessProfiles { get; set; } = null!;

    /// <summary>
    /// Permissões do usuário logado conforme o perfil de acesso (administradores têm todas).
    /// </summary>
    protected Monitaris.Server.Models.UserPermissions Permissions => AccessProfiles.GetPermissions(User);

    protected MonitarisUser? User { get; private set; }

    protected string? UserName => User?.UserName;

    [MemberNotNull(nameof(User), nameof(UserName))]
    protected void EnsureUserSet()
    {
        if (User is null)
        {
            throw new InvalidOperationException("User has not been set.");
        }

        if (UserName is null)
        {
            throw new InvalidOperationException("UserName has not been set.");
        }
    }

    protected override async Task OnInitializedAsync()
    {
        var userResult = await AuthService.GetUser();
        if (userResult.IsSuccess)
        {
            User = userResult.Value;
        }
        await base.OnInitializedAsync();
    }
}
