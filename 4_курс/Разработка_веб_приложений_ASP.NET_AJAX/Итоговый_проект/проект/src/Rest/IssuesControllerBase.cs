using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Rest;

[ApiController, IgnoreAntiforgeryToken]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public abstract class IssuesControllerBase<T>(Db db, IAuthorizationService authorization, WorkspaceAccess access, BoardEvents events) : ControllerBase
    where T : IssueV1
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole("Admin");
    protected abstract T ToDto(WorkItem issue);
    protected abstract string Version { get; }

    protected async Task<ActionResult<IReadOnlyList<T>>> ListIssues(CancellationToken ct)
    {
        var query = db.Tasks.AsNoTracking().Include(issue => issue.Assignee).AsQueryable();
        if (!IsAdmin)
            query = query.Where(issue => issue.CreatorId == UserId);

        var issues = await query.OrderBy(issue => issue.Key).ToListAsync(ct);
        return Ok(issues.Select(ToDto).ToArray());
    }

    protected async Task<ActionResult<T>> FindIssue(string id, CancellationToken ct)
    {
        var issue = await db.Tasks.AsNoTracking().Include(item => item.Assignee).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (issue is null)
            return NotFound();
        if (!await CanEditAsync(issue))
            return Forbid(JwtBearerDefaults.AuthenticationScheme);
        Response.Headers.ETag = VersionTag(issue.Version);
        return Ok(ToDto(issue));
    }

    protected async Task<ActionResult<T>> CreateIssue(CreateIssueInput input, Guid? requestId, CancellationToken ct)
    {
        if (input.Title.Trim().Length < 2)
            return InvalidTitle();
        if (requestId == Guid.Empty)
        {
            ModelState.AddModelError("Idempotency-Key", "Идентификатор запроса должен быть непустым UUID.");
            return ValidationProblem(ModelState);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var board = await db.Boards.Include(b => b.Project).SingleOrDefaultAsync(b => b.Id == input.BoardId, ct);
        if (board is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Доска не найдена.");
        if (!await CanWriteOnProjectAsync(board.ProjectId, ct))
            return Forbid(JwtBearerDefaults.AuthenticationScheme);

        var scope = $"RestIssues{Version}";
        string? fingerprint = null;
        if (requestId is { } key)
        {
            fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { input.BoardId, Title = input.Title.Trim(), Description = input.Description ?? "",
                    input.Status, input.Priority, input.Type })));
            var prior = await db.CreationReceipts.FindAsync([UserId, scope, key], ct);
            if (prior is not null)
            {
                if (prior.Fingerprint != fingerprint)
                    return ConflictProblem("Этот Idempotency-Key уже использован для другого запроса.");
                var replay = JsonSerializer.Deserialize<T>(prior.ResponseJson)!;
                return CreatedIssue(replay);
            }
        }

        var id = Guid.NewGuid().ToString("N");
        var issue = new WorkItem
        {
            Id = id,
            Key = WorkspaceAccess.ReserveTaskKey(board.Project),
            BoardId = board.Id,
            CreatorId = UserId
        };
        ApplyInput(issue, input);
        var dto = ToDto(issue);
        db.Tasks.Add(issue);
        if (requestId is { } receiptKey)
        {
            db.CreationReceipts.Add(new CreationReceipt
            {
                UserId = UserId,
                Scope = scope,
                RequestId = receiptKey,
                Fingerprint = fingerprint!,
                ResponseJson = JsonSerializer.Serialize(dto)
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await events.TaskChanged(board.ProjectId, issue.Id);
        return CreatedIssue(dto);
    }

    protected async Task<IActionResult> UpdateIssue(string id, IssueInput input, string ifMatch, CancellationToken ct)
    {
        if (input.Title.Trim().Length < 2)
            return InvalidTitle();
        if (!TryReadVersion(ifMatch, out var version))
            return InvalidVersion();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var issue = await LoadForWriteAsync(id, ct);
        if (issue is null)
            return NotFound();
        if (!await CanEditAsync(issue) || !await CanWriteOnProjectAsync(issue.Board.ProjectId, ct))
            return Forbid(JwtBearerDefaults.AuthenticationScheme);
        if (issue.Version != version)
            return Problem(statusCode: StatusCodes.Status412PreconditionFailed, title: "Задача уже изменена. Получите её актуальную версию.");
        if (issue.Sprint?.Status == "closed")
            return ConflictProblem("Задачу из закрытого спринта нельзя изменить.");

        ApplyInput(issue, input);
        if (!db.ChangeTracker.HasChanges())
            return NoContent();

        issue.Version++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await events.TaskChanged(issue.Board.ProjectId, issue.Id);
        return NoContent();
    }

    protected async Task<IActionResult> DeleteIssue(string id, string ifMatch, CancellationToken ct)
    {
        if (!TryReadVersion(ifMatch, out var version))
            return InvalidVersion();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var issue = await LoadForWriteAsync(id, ct);
        if (issue is null)
            return NotFound();
        if (!await CanEditAsync(issue) || !await CanWriteOnProjectAsync(issue.Board.ProjectId, ct))
            return Forbid(JwtBearerDefaults.AuthenticationScheme);
        if (issue.Version != version)
            return Problem(statusCode: StatusCodes.Status412PreconditionFailed, title: "Задача уже изменена. Получите её актуальную версию.");
        if (issue.Sprint?.Status == "closed")
            return ConflictProblem("Задачу из закрытого спринта нельзя удалить.");

        db.Tasks.Remove(issue);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await events.TaskChanged(issue.Board.ProjectId, issue.Id);
        return NoContent();
    }

    private CreatedResult CreatedIssue(T issue)
    {
        Response.Headers.ETag = VersionTag(issue.Version);
        return Created($"/api/{Version}/issues/{issue.Id}", issue);
    }

    private static string VersionTag(int version) => $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";

    private static bool TryReadVersion(string ifMatch, out int version)
    {
        version = 0;
        return ifMatch.Length > 2 && int.TryParse(ifMatch.AsSpan(1, ifMatch.Length - 2),
            NumberStyles.None, CultureInfo.InvariantCulture, out version)
            && version > 0 && ifMatch == VersionTag(version);
    }

    private ActionResult InvalidVersion()
    {
        ModelState.AddModelError("If-Match", "Передайте ETag задачи в заголовке If-Match, например \"1\".");
        return ValidationProblem(ModelState);
    }

    private async Task<bool> CanEditAsync(WorkItem issue) =>
        (await authorization.AuthorizeAsync(User, issue, WorkspaceAccess.EditTask)).Succeeded;

    private async Task<bool> CanWriteOnProjectAsync(string projectId, CancellationToken ct) =>
        IsAdmin || await access.RoleAsync(projectId, User, ct) is not null;

    private Task<WorkItem?> LoadForWriteAsync(string id, CancellationToken ct) => db.Tasks
        .Include(issue => issue.Board)
        .Include(issue => issue.Sprint)
        .SingleOrDefaultAsync(issue => issue.Id == id, ct);

    private ActionResult InvalidTitle()
    {
        ModelState.AddModelError(nameof(IssueInput.Title), "Название должно содержать не менее двух символов.");
        return ValidationProblem(ModelState);
    }

    private ObjectResult ConflictProblem(string title) => Problem(statusCode: StatusCodes.Status409Conflict, title: title);

    private static void ApplyInput(WorkItem issue, IssueInput input)
    {
        issue.Title = input.Title.Trim();
        issue.Description = input.Description ?? "";
        issue.Status = input.Status;
        issue.Priority = input.Priority;
        issue.Type = input.Type;
    }
}
