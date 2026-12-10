using Kanban.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kanban.Pages.Account;

[Authorize]
public sealed class ProfileModel(UserManager<AppUser> users) : PageModel
{
    public AppUser Account { get; private set; } = null!;
    public IList<string> Roles { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        var account = await users.GetUserAsync(User);
        if (account is null)
        {
            return Challenge();
        }

        Account = account;
        Roles = await users.GetRolesAsync(account);
        return Page();
    }
}
