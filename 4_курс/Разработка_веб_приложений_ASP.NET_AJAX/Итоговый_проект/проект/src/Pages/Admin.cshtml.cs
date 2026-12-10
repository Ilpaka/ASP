using Kanban.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages;

[Authorize(Roles = "Admin")]
public sealed class AdminModel(Db db) : PageModel
{
    public IReadOnlyList<UserRow> Users { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Users = await db.Users.AsNoTracking().OrderBy(user => user.UserName)
            .Select(user => new UserRow(user.Name, user.UserName, user.Email,
                (from membership in db.UserRoles
                 join role in db.Roles on membership.RoleId equals role.Id
                 where membership.UserId == user.Id
                 orderby role.Name
                 select role.Name).ToList()))
            .ToListAsync(cancellationToken);
    }

    public sealed record UserRow(string Name, string? Login, string? Email, List<string?> Roles);
}
