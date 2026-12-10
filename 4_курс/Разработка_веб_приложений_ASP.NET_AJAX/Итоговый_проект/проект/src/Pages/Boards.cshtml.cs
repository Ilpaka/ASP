using System.Security.Claims;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages;

[Authorize]
public sealed class BoardsModel(Db db, IAuthorizationService authorization) : PageModel
{
    public IReadOnlyList<Project> Projects { get; private set; } = [];
    public HashSet<string> EditableTaskIds { get; } = new(StringComparer.Ordinal);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var projects = db.Projects.AsNoTracking();
        if (!User.IsInRole("Admin"))
        {
            projects = projects.Where(project => project.Members.Any(member => member.UserId == userId));
        }

        Projects = await projects.Include(project => project.Boards).ThenInclude(board => board.Tasks)
            .ThenInclude(task => task.Sprint)
            .OrderBy(project => project.Name).ThenBy(project => project.Id)
            .ToListAsync(cancellationToken);

        var openTasks = Projects.SelectMany(project => project.Boards)
            .SelectMany(board => board.Tasks)
            .Where(task => task.Sprint?.Status != "closed");

        foreach (var task in openTasks)
        {
            var decision = await authorization.AuthorizeAsync(User, task, WorkspaceAccess.EditTask);
            if (decision.Succeeded)
            {
                EditableTaskIds.Add(task.Id);
            }
        }
    }
}
