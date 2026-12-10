using System.Globalization;
using Kanban.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Workspace;

[ApiController]
[Authorize]
[ApiExplorerSettings(IgnoreApi = true)]
[TypeFilter(typeof(WorkspaceErrorFilter))]
[Route("workspace")]
public sealed class WorkspaceController(
    Db db, WorkspaceAccess access, WorkspaceMutations mutations, BoardEvents events,
    UserManager<AppUser> users, SignInManager<AppUser> signIn, IAuthorizationService authorization,
    IAntiforgery antiforgery) : ControllerBase
{
    private static readonly string[] TaskStatuses = ["todo", "inProgress", "review", "done"];
    private static readonly string[] TaskPriorities = ["low", "medium", "high", "urgent"];
    private static readonly string[] TaskTypes = ["task", "bug", "story"];

    [AllowAnonymous]
    [HttpGet("session")]
    public async Task<IActionResult> Session()
    {
        Response.Headers.CacheControl = "no-store";
        if (!User.Identity!.IsAuthenticated)
            return Unauthorized(SessionData(null));

        var user = await users.GetUserAsync(User);
        return user is null ? Unauthorized() : Ok(SessionData(user));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginInput request)
    {
        Response.Headers.CacheControl = "no-store";
        if (User.Identity!.IsAuthenticated)
            return Conflict(new { message = "Выйдите из текущей учётной записи, чтобы войти заново." });

        var username = Required(request.Username, 1, 256, "Введите логин или e-mail.");
        var password = request.Password ?? "";
        var user = await users.FindByNameAsync(username) ?? await users.FindByEmailAsync(username);
        if (user is null || password.Length is 0 or > 1024)
            return Unauthorized(new { message = "Неверный логин или пароль." });

        var result = await signIn.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true);
        if (!result.Succeeded)
            return Unauthorized(new { message = result.IsLockedOut ? "Вход временно заблокирован. Попробуйте позже." : "Неверный логин или пароль." });

        HttpContext.User = await signIn.CreateUserPrincipalAsync(user);
        return Ok(SessionData(user));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return NoContent();
    }

    [HttpGet("projects")]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (User.IsInRole("Admin"))
            return Ok(await db.Projects.AsNoTracking().OrderBy(project => project.Id != "orbita").ThenBy(project => project.Name)
                .Select(project => new ProjectDto(project.Id, project.Name, project.Description, WorkspaceAccess.Owner, project.Key))
                .ToListAsync(ct));

        return Ok(await db.ProjectMembers.AsNoTracking().Where(member => member.UserId == userId)
            .OrderBy(member => member.ProjectId != "orbita").ThenBy(member => member.Project.Name)
            .Select(member => new ProjectDto(member.ProjectId, member.Project.Name, member.Project.Description, member.Role, member.Project.Key))
            .ToListAsync(ct));
    }

    [HttpPost("projects")]
    public async Task<IActionResult> AddProject(ProjectInput request, CancellationToken ct)
    {
        var name = Required(request.Name, 2, 100, "Название проекта должно содержать от 2 до 100 символов.");
        var description = Limited(request.Description, 500, "Описание проекта должно содержать не более 500 символов.");
        var userId = CurrentUserId;
        var result = await mutations.CreateAsync(userId, "workspace:project", request.RequestId, request, async () =>
        {
            var id = NewId();
            var key = await BuildProjectKey(name, ct);
            var project = new Project { Id = id, Name = name, Description = description, CreatorId = userId, Key = key };
            project.Members.Add(new ProjectMember { UserId = userId, Role = WorkspaceAccess.Owner });
            project.Boards.Add(new Board { Id = NewId(), Name = "Команда проекта" });
            db.Projects.Add(project);
            return new ProjectDto(id, name, description, WorkspaceAccess.Owner, key);
        }, ct);
        return CreatedJson(result.Json);
    }

    [HttpGet("projects/{projectId}")]
    public async Task<IActionResult> Details(string projectId, CancellationToken ct)
    {
        // Use a deferred read transaction so all the lists describe the same snapshot.
        await db.Database.OpenConnectionAsync(ct);
        await using var tx = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        await db.Database.UseTransactionAsync(tx, ct);

        var role = await RequireRole(projectId, ct);
        var project = await db.Projects.AsNoTracking().SingleAsync(value => value.Id == projectId, ct);
        var members = await db.ProjectMembers.AsNoTracking().Where(value => value.ProjectId == projectId)
            .OrderBy(value => value.User.Name).Select(value => new WorkspaceUser(value.UserId, value.User.Name, value.User.UserName)).ToListAsync(ct);
        var boards = await db.Boards.AsNoTracking().Where(value => value.ProjectId == projectId)
            .OrderBy(value => value.Id != "orbita-product").ThenBy(value => value.Name)
            .Select(value => new BoardDto(value.Id, value.Name)).ToListAsync(ct);
        var sprints = await db.Sprints.AsNoTracking().Where(value => value.Board.ProjectId == projectId).OrderByDescending(value => value.StartDate).ToListAsync(ct);
        var tasks = await db.Tasks.AsNoTracking().Where(value => value.Board.ProjectId == projectId)
            .Include(value => value.Sprint).OrderBy(value => value.CreatedAt).ThenBy(value => value.Id).ToListAsync(ct);

        var taskDtos = new List<TaskDto>(tasks.Count);
        foreach (var task in tasks)
            taskDtos.Add(TaskDto.From(task, await MayEdit(task)));

        return Ok(new
        {
            project.Id, project.Name, project.Description, role, project.Key, members, boards,
            sprints = sprints.Select(SprintDto.From),
            tasks = taskDtos
        });
    }

    [HttpPost("projects/{projectId}/boards")]
    public async Task<IActionResult> AddBoard(string projectId, BoardInput request, CancellationToken ct)
    {
        var name = Required(request.Name, 2, 100, "Название доски должно содержать от 2 до 100 символов.");
        var result = await mutations.CreateAsync(CurrentUserId, $"workspace:board:{projectId}", request.RequestId, request, () =>
        {
            var board = new Board { Id = NewId(), ProjectId = projectId, Name = name };
            db.Boards.Add(board);
            return Task.FromResult(new BoardDto(board.Id, board.Name));
        }, ct, () => RequireOwner(projectId, ct));
        if (!result.Replayed)
            await events.ProjectChanged(projectId);
        return CreatedJson(result.Json);
    }

    [HttpPost("projects/{projectId}/members")]
    public async Task<IActionResult> AddMember(string projectId, MemberInput request, CancellationToken ct)
    {
        var username = Required(request.Username, 1, 256, "Введите логин участника.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireOwner(projectId, ct);
        var user = await users.FindByNameAsync(username);
        if (user is null)
            throw new WorkspaceException(404, "Пользователь с таким логином не найден.");

        if (await db.ProjectMembers.FindAsync([projectId, user.Id], ct) is not null)
            return Ok(WorkspaceUser.From(user));

        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = user.Id, Role = WorkspaceAccess.Member });
        await SaveAndCommit(tx, ct);
        await events.ProjectChanged(projectId);
        return Ok(WorkspaceUser.From(user));
    }

    [HttpPost("projects/{projectId}/sprints")]
    public async Task<IActionResult> AddSprint(string projectId, SprintInput request, CancellationToken ct)
    {
        var name = Required(request.Name, 2, 100, "Название спринта должно содержать от 2 до 100 символов.");
        var goal = Limited(request.Goal, 500, "Цель спринта должна содержать не более 500 символов.");
        if (request.StartDate > request.EndDate)
            throw new WorkspaceException(400, "Дата окончания должна быть позже даты начала или совпадать с ней.");

        var result = await mutations.CreateAsync(CurrentUserId, $"workspace:sprint:{projectId}", request.RequestId, request, async () =>
        {
            var boardId = await RequireBoard(projectId, request.BoardId, ct);
            var sprint = new Sprint
            {
                Id = NewId(), BoardId = boardId, Name = name, Goal = goal,
                StartDate = request.StartDate, EndDate = request.EndDate
            };
            db.Sprints.Add(sprint);
            return SprintDto.From(sprint);
        }, ct, () => RequireOwner(projectId, ct));
        if (!result.Replayed)
            await events.ProjectChanged(projectId);
        return CreatedJson(result.Json);
    }

    [HttpPost("projects/{projectId}/sprints/{sprintId}/start")]
    public Task<IActionResult> StartSprint(string projectId, string sprintId, VersionInput request, CancellationToken ct) =>
        ChangeSprint(projectId, sprintId, request.Version, start: true, ct);

    [HttpPost("projects/{projectId}/sprints/{sprintId}/close")]
    public Task<IActionResult> CloseSprint(string projectId, string sprintId, VersionInput request, CancellationToken ct) =>
        ChangeSprint(projectId, sprintId, request.Version, start: false, ct);

    private async Task<IActionResult> ChangeSprint(string projectId, string sprintId, int version, bool start, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireOwner(projectId, ct);
        var sprint = await db.Sprints.SingleOrDefaultAsync(value => value.Id == sprintId && value.Board.ProjectId == projectId, ct)
            ?? throw new WorkspaceException(404, "Спринт не найден.");
        RequireVersion(sprint.Version, version);
        if (start)
        {
            if (sprint.Status != "planned")
                throw new WorkspaceException(409, "Запустить можно только запланированный спринт.");
            if (await db.Sprints.AnyAsync(value => value.BoardId == sprint.BoardId && value.Status == "active", ct))
                throw new WorkspaceException(409, "На этой доске уже идёт спринт.");

            sprint.Status = "active";
        }
        else
        {
            if (sprint.Status != "active")
                throw new WorkspaceException(409, "Закрыть можно только активный спринт.");
            sprint.Status = "closed";
            await db.Tasks.Where(task => task.SprintId == sprint.Id && task.Status != "done")
                .ExecuteUpdateAsync(setters => setters.SetProperty(task => task.SprintId, (string?)null)
                    .SetProperty(task => task.Version, task => task.Version + 1), ct);
        }

        sprint.Version++;
        await SaveAndCommit(tx, ct);
        await events.ProjectChanged(projectId);
        return Ok(SprintDto.From(sprint));
    }

    [HttpGet("projects/{projectId}/tasks/{taskId}")]
    public async Task<IActionResult> GetTask(string projectId, string taskId, CancellationToken ct)
    {
        await RequireRole(projectId, ct);
        var task = await FindTask(projectId, taskId, ct);
        return Ok(TaskDto.From(task, await MayEdit(task)));
    }

    [HttpGet("projects/{projectId}/tasks/{taskId}/comments")]
    public async Task<IActionResult> Comments(string projectId, string taskId, CancellationToken ct)
    {
        await RequireRole(projectId, ct);
        var comments = await db.Tasks.AsNoTracking()
            .Where(task => task.Id == taskId && task.Board.ProjectId == projectId)
            .Select(task => task.Comments.OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id)
                .Select(comment => new CommentDto(comment.Id, comment.TaskId, comment.AuthorId, comment.Author.Name,
                    comment.Body, comment.CreatedAt)).ToList()).SingleOrDefaultAsync(ct)
            ?? throw new WorkspaceException(404, "Задача не найдена.");
        return Ok(comments);
    }

    [HttpPost("projects/{projectId}/tasks/{taskId}/comments")]
    public async Task<IActionResult> AddComment(string projectId, string taskId, CommentInput request, CancellationToken ct)
    {
        var body = Required(request.Body, 1, 1200, "Комментарий должен содержать от 1 до 1200 символов.");
        var userId = CurrentUserId;
        var result = await mutations.CreateAsync(userId, $"workspace:comment:{projectId}:{taskId}", request.RequestId, request, async () =>
        {
            var task = await FindTask(projectId, taskId, ct);
            if (task.Sprint?.Status == "closed")
                throw new WorkspaceException(409, "Карточки закрытого спринта доступны только для просмотра.");

            var author = await db.Users.Where(user => user.Id == userId).Select(user => user.Name).SingleAsync(ct);
            var comment = new TaskComment { Id = NewId(), TaskId = task.Id, AuthorId = userId, Body = body };
            db.Comments.Add(comment);
            return new CommentDto(comment.Id, task.Id, userId, author, comment.Body, comment.CreatedAt);
        }, ct, () => RequireRole(projectId, ct));
        if (!result.Replayed)
            await events.TaskChanged(projectId, taskId);
        return CreatedJson(result.Json);
    }

    [HttpPost("projects/{projectId}/tasks")]
    public async Task<IActionResult> AddTask(string projectId, TaskInput request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var result = await mutations.CreateAsync(userId, $"workspace:task:{projectId}", request.RequestId, request, async () =>
        {
            var boardId = await RequireBoard(projectId, request.BoardId, ct);
            var project = await db.Projects.SingleAsync(value => value.Id == projectId, ct);
            var id = NewId();
            var task = new WorkItem { Id = id, BoardId = boardId, CreatorId = userId, Key = WorkspaceAccess.ReserveTaskKey(project) };
            await ApplyFields(task, projectId, request, ct);
            db.Tasks.Add(task);
            return TaskDto.From(task, true);
        }, ct, () => RequireRole(projectId, ct));
        if (!result.Replayed)
            await events.ProjectChanged(projectId);
        return CreatedJson(result.Json);
    }

    [HttpPut("projects/{projectId}/tasks/{taskId}")]
    public Task<IActionResult> EditTask(string projectId, string taskId, TaskEditInput request, CancellationToken ct) =>
        ChangeTask(projectId, taskId, request.Version, task => ApplyFields(task, projectId, request, ct), ct);

    [HttpPatch("projects/{projectId}/tasks/{taskId}/status")]
    public Task<IActionResult> MoveTask(string projectId, string taskId, StatusInput request, CancellationToken ct) =>
        ChangeTask(projectId, taskId, request.Version, task =>
        {
            task.Status = Choice(request.Status, TaskStatuses, "Укажите допустимый статус задачи.");
            return Task.CompletedTask;
        }, ct);

    private async Task<IActionResult> ChangeTask(string projectId, string taskId, int version, Func<WorkItem, Task> change, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireRole(projectId, ct);
        var task = await FindTask(projectId, taskId, ct);
        if (!(await authorization.AuthorizeAsync(User, task, WorkspaceAccess.EditTask)).Succeeded)
            return Forbid();
        RequireVersion(task.Version, version);
        if (task.Sprint?.Status == "closed")
            throw new WorkspaceException(409, "Карточки закрытого спринта доступны только для просмотра.");

        await change(task);
        task.Version++;
        await SaveAndCommit(tx, ct);
        await events.TaskChanged(projectId, task.Id);
        return Ok(TaskDto.From(task, true));
    }

    private async Task ApplyFields(WorkItem task, string projectId, ITaskFields request, CancellationToken ct)
    {
        task.Title = Required(request.Title, 2, 120, "Название задачи должно содержать от 2 до 120 символов.");
        task.Description = Limited(request.Description, 3000, "Описание задачи должно содержать не более 3000 символов.");
        task.Status = Choice(request.Status, TaskStatuses, "Укажите допустимый статус задачи.");
        task.Priority = Choice(request.Priority, TaskPriorities, "Укажите допустимый приоритет.");
        task.Type = Choice(request.Type, TaskTypes, "Укажите допустимый тип задачи.");

        var assignee = request.AssigneeId?.Trim();
        if (string.IsNullOrEmpty(assignee))
            task.AssigneeId = null;
        else
        {
            if (!await db.ProjectMembers.AnyAsync(member => member.ProjectId == projectId && member.UserId == assignee, ct))
                throw new WorkspaceException(400, "Исполнитель должен быть участником проекта.");
            task.AssigneeId = assignee;
        }

        var sprintId = request.SprintId?.Trim();
        if (string.IsNullOrEmpty(sprintId))
            task.SprintId = null;
        else
        {
            var sprint = await db.Sprints.SingleOrDefaultAsync(value => value.Id == sprintId && value.BoardId == task.BoardId, ct)
                ?? throw new WorkspaceException(400, "Выберите спринт этой доски.");
            if (sprint.Status == "closed")
                throw new WorkspaceException(409, "Нельзя добавить задачу в закрытый спринт.");
            task.SprintId = sprint.Id;
        }
    }

    private async Task<bool> MayEdit(WorkItem task) =>
        task.Sprint?.Status != "closed" && (await authorization.AuthorizeAsync(User, task, WorkspaceAccess.EditTask)).Succeeded;

    private string CurrentUserId => WorkspaceAccess.UserId(User);

    private object SessionData(AppUser? user) => new
    {
        user = user is not null ? WorkspaceUser.From(user) : null,
        csrfToken = antiforgery.GetAndStoreTokens(HttpContext).RequestToken
    };

    private async Task<WorkItem> FindTask(string projectId, string taskId, CancellationToken ct) =>
        await db.Tasks.Include(value => value.Sprint)
            .SingleOrDefaultAsync(value => value.Id == taskId && value.Board.ProjectId == projectId, ct)
        ?? throw new WorkspaceException(404, "Задача не найдена.");

    private async Task<string> RequireRole(string projectId, CancellationToken ct) =>
        await access.RoleAsync(projectId, User, ct)
        ?? throw new WorkspaceException(403, "У вас нет доступа к проекту.");

    private async Task RequireOwner(string projectId, CancellationToken ct)
    {
        if (await RequireRole(projectId, ct) != WorkspaceAccess.Owner)
            throw new WorkspaceException(403, "Настройки проекта доступны его владельцу.");
    }

    private async Task<string> RequireBoard(string projectId, string? boardId, CancellationToken ct) =>
        await db.Boards.Where(value => value.Id == boardId && value.ProjectId == projectId).Select(value => value.Id).SingleOrDefaultAsync(ct)
        ?? throw new WorkspaceException(400, "Выберите доску проекта.");

    private async Task SaveAndCommit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void RequireVersion(int current, int requested)
    {
        if (current != requested)
            throw new WorkspaceException(409, "Данные уже изменились. Обновите проект и повторите действие.");
    }

    private static string Required(string? input, int min, int max, string message)
    {
        var value = input?.Trim() ?? "";
        if (value.Length < min || value.Length > max)
            throw new WorkspaceException(400, message);
        return value;
    }

    private static string Limited(string? input, int max, string message) => Required(input, 0, max, message);

    private static string Choice(string? input, string[] options, string message) =>
        options.Contains(input, StringComparer.Ordinal) ? input! : throw new WorkspaceException(400, message);

    private static string NewId() => Guid.NewGuid().ToString("N");

    private async Task<string> BuildProjectKey(string name, CancellationToken ct)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var stem = words.Length > 1 ? new string(words.Take(4).Select(word => word[0]).ToArray()) : name[..Math.Min(name.Length, 4)];
        var letters = new string(stem.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var prefix = letters.Length >= 2 ? letters : "PRJ";
        var key = prefix;
        var suffix = 2;
        while (await db.Projects.AnyAsync(project => project.Key == key, ct))
            key = prefix + (suffix++).ToString(CultureInfo.InvariantCulture);
        return key;
    }

    private static ContentResult CreatedJson(string json) => new() { Content = json, ContentType = "application/json", StatusCode = 201 };
}

public sealed class WorkspaceErrorFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is WorkspaceException error)
        {
            context.Result = new ObjectResult(new { message = error.Message }) { StatusCode = error.StatusCode };
            context.ExceptionHandled = true;
        }
        else if (context.Exception is DbUpdateConcurrencyException)
        {
            context.Result = new ConflictObjectResult(new { message = "Данные уже изменились. Обновите проект и повторите действие." });
            context.ExceptionHandled = true;
        }
    }
}
