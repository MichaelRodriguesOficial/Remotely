using Microsoft.AspNetCore.Identity;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Components.Account;

internal sealed class IdentityUserAccessor(UserManager<MonitarisUser> userManager, IdentityRedirectManager redirectManager)
{
    public async Task<MonitarisUser> GetRequiredUserAsync(HttpContext context)
    {
        var user = await userManager.GetUserAsync(context.User);

        if (user is null)
        {
            redirectManager.RedirectToWithStatus("Account/InvalidUser", $"Error: Unable to load user with ID '{userManager.GetUserId(context.User)}'.", context);
        }

        return user;
    }
}
