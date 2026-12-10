using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages;

[Authorize]
public sealed class BoardModel(Db db, WorkspaceAccess access) : PageModel
{
    public string? BoardId { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return Page();
        }

        var projectId = await db.Boards.Where(board => board.Id == id)
            .Select(board => board.ProjectId).SingleOrDefaultAsync(cancellationToken);
        if (projectId is null)
        {
            return NotFound();
        }

        if (await access.RoleAsync(projectId, User, cancellationToken) is null)
        {
            return Forbid();
        }

        BoardId = id;
        return Page();
    }
}
