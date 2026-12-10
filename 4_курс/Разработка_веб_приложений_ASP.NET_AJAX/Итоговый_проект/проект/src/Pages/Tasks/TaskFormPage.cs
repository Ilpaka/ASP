using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanban.Pages.Tasks;

public abstract class TaskFormPage(Db db, WorkspaceAccess access, IAuthorizationService authorization)
    : TaskPage(db, access, authorization)
{
    public bool CanSubmit { get; private set; } = true;
    public bool CanReload { get; private set; }

    protected IActionResult RenderForm()
    {
        if (Item.Sprint?.Status == "closed")
        {
            return FormConflict(TaskPageChanges.Outcome.ClosedSprint, isPost: false);
        }

        return Page();
    }

    protected IActionResult Finish(TaskPageChanges.Outcome outcome, string destination, object? routeValues = null)
        => outcome switch
        {
            TaskPageChanges.Outcome.Saved => RedirectToPage(destination, routeValues),
            TaskPageChanges.Outcome.Missing => NotFound(),
            TaskPageChanges.Outcome.Denied => Forbid(),
            _ => FormConflict(outcome, isPost: true)
        };

    private IActionResult FormConflict(TaskPageChanges.Outcome outcome, bool isPost)
    {
        CanSubmit = false;
        CanReload = outcome == TaskPageChanges.Outcome.VersionConflict;
        ModelState.AddModelError(string.Empty, CanReload
            ? "Задача уже изменилась. Загрузите текущую версию перед сохранением."
            : "Задача находится в закрытом спринте.");
        if (isPost)
        {
            Response.StatusCode = StatusCodes.Status409Conflict;
        }

        return Page();
    }
}
