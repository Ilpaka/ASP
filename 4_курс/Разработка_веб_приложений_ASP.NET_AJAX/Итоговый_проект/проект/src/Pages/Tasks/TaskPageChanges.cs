using System.Security.Claims;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages.Tasks;

public sealed class TaskPageChanges(
    Db db, WorkspaceAccess access, IAuthorizationService authorization, BoardEvents events)
{
    public Task<Outcome> EditAsync(string id, int version, string title, string description,
        ClaimsPrincipal user, CancellationToken cancellationToken)
        => ChangeAsync(id, version, user, task =>
        {
            task.Title = title;
            task.Description = description;
            task.Version++;
        }, cancellationToken);

    public Task<Outcome> DeleteAsync(string id, int version, ClaimsPrincipal user, CancellationToken cancellationToken)
        => ChangeAsync(id, version, user, task => db.Tasks.Remove(task), cancellationToken);

    private async Task<Outcome> ChangeAsync(string id, int version, ClaimsPrincipal user,
        Action<WorkItem> change, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var task = await db.Tasks.Include(item => item.Board).Include(item => item.Sprint)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (task is null)
        {
            return Outcome.Missing;
        }

        var projectId = task.Board.ProjectId;
        if (await access.RoleAsync(projectId, user, cancellationToken) is null
            || !(await authorization.AuthorizeAsync(user, task, WorkspaceAccess.EditTask)).Succeeded)
        {
            return Outcome.Denied;
        }

        if (task.Sprint?.Status == "closed")
        {
            return Outcome.ClosedSprint;
        }

        if (task.Version != version)
        {
            return Outcome.VersionConflict;
        }

        change(task);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Outcome.VersionConflict;
        }

        await transaction.CommitAsync(cancellationToken);
        await events.TaskChanged(projectId, id);
        return Outcome.Saved;
    }

    public enum Outcome
    {
        Saved,
        Missing,
        Denied,
        ClosedSprint,
        VersionConflict
    }
}
