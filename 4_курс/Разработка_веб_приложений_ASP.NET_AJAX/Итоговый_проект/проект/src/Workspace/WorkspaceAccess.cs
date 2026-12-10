using System.Globalization;
using System.Security.Claims;
using Kanban.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Workspace;

public sealed class WorkspaceAccess(Db db)
{
    public const string Owner = "owner";
    public const string Member = "member";
    public const string EditTask = "EditTask";

    public async Task<string?> RoleAsync(string projectId, ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.IsInRole("Admin"))
            return await db.Projects.AnyAsync(project => project.Id == projectId, ct) ? Owner : null;

        var userId = UserId(user);
        return await db.ProjectMembers
            .Where(member => member.ProjectId == projectId && member.UserId == userId)
            .Select(member => member.Role)
            .SingleOrDefaultAsync(ct);
    }

    public static string UserId(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Missing user identifier");

    // Call while holding a write transaction with a tracked project.
    public static string ReserveTaskKey(Project project)
    {
        var number = project.NextIssueNumber;
        project.NextIssueNumber = checked(number + 1);
        return $"{project.Key}-{number.ToString(CultureInfo.InvariantCulture)}";
    }
}
