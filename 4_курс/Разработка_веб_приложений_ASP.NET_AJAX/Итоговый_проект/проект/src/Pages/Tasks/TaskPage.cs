using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages.Tasks;

[Authorize]
public abstract class TaskPage(Db db, WorkspaceAccess access, IAuthorizationService authorization) : PageModel
{
    public WorkItem Item { get; private set; } = null!;

    public bool CanEdit { get; private set; }

    protected async Task<IActionResult?> LoadAsync(string id, bool requireEdit, CancellationToken cancellationToken)
    {
        var item = await db.Tasks.AsNoTracking()
            .Include(task => task.Board).ThenInclude(board => board.Project)
            .Include(task => task.Creator)
            .Include(task => task.Sprint)
            .SingleOrDefaultAsync(task => task.Id == id, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        if (await access.RoleAsync(item.Board.ProjectId, User, cancellationToken) is null)
        {
            return Forbid();
        }

        Item = item;
        CanEdit = (await authorization.AuthorizeAsync(User, item, WorkspaceAccess.EditTask)).Succeeded;
        return requireEdit && !CanEdit ? Forbid() : null;
    }

    public static string StatusLabel(string status) => status switch
    {
        "todo" => "К выполнению",
        "inProgress" => "В работе",
        "review" => "На проверке",
        "done" => "Готово",
        _ => status
    };
}
