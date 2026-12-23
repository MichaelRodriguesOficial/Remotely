using Monitaris.Server.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Monitaris.Server.Services;

namespace Monitaris.Server.Pages;

[ServiceFilter(typeof(ViewerAuthorizationFilter))]
public class ViewerModel(IDataService _dataService) : PageModel
{
    public string UserDisplayName { get; private set; } = string.Empty;

    public async Task OnGet()
    {
        UserDisplayName = await GetUserDisplayName();
    }

    private async Task<string> GetUserDisplayName()
    {
        if (string.IsNullOrWhiteSpace(User?.Identity?.Name))
        {
            return string.Empty;
        }

        var userResult = await _dataService.GetUserByName(User.Identity.Name);
        if (!userResult.IsSuccess)
        {
            return string.Empty;
        }

        var user = userResult.Value;
        return user.UserOptions?.DisplayName ?? user.UserName ?? string.Empty;
    }
}
