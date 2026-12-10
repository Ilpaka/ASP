using Kanban.Data;

namespace Kanban.Workspace;

public sealed record LoginInput(string? Username, string? Password);
public sealed record ProjectInput(Guid RequestId, string? Name, string? Description);
public sealed record BoardInput(Guid RequestId, string? Name);
public sealed record MemberInput(string? Username);
public sealed record SprintInput(Guid RequestId, string? BoardId, string? Name, string? Goal, DateOnly? StartDate, DateOnly? EndDate);
public sealed record VersionInput(int Version);
public sealed record StatusInput(int Version, string? Status);
public sealed record CommentInput(Guid RequestId, string? Body);
public sealed record CommentDto(string Id, string TaskId, string AuthorId, string AuthorName, string Body, DateTimeOffset CreatedAt);

public interface ITaskFields
{
    string? SprintId { get; }
    string? Title { get; }
    string? Description { get; }
    string? Status { get; }
    string? Priority { get; }
    string? Type { get; }
    string? AssigneeId { get; }
}

public sealed record TaskInput(Guid RequestId, string? BoardId, string? SprintId, string? Title, string? Description,
    string? Status, string? Priority, string? Type, string? AssigneeId) : ITaskFields;
public sealed record TaskEditInput(int Version, string? SprintId, string? Title, string? Description,
    string? Status, string? Priority, string? Type, string? AssigneeId) : ITaskFields;

public sealed record WorkspaceUser(string Id, string Name, string? Username)
{
    public static WorkspaceUser From(AppUser user) => new(user.Id, user.Name, user.UserName);
}
public sealed record ProjectDto(string Id, string Name, string Description, string Role, string Key);
public sealed record BoardDto(string Id, string Name);
public sealed record SprintDto(string Id, string BoardId, string Name, string Goal, DateOnly? StartDate, DateOnly? EndDate,
    string Status, int Version)
{
    public static SprintDto From(Sprint sprint) =>
        new(sprint.Id, sprint.BoardId, sprint.Name, sprint.Goal, sprint.StartDate, sprint.EndDate, sprint.Status, sprint.Version);
}

public sealed record TaskDto(string Id, string BoardId, string? SprintId, string Title, string Description, string Status,
    string Priority, string Type, string? AssigneeId, string CreatorId, bool CanEdit, int Version, string Key)
{
    public static TaskDto From(WorkItem task, bool canEdit) =>
        new(task.Id, task.BoardId, task.SprintId, task.Title, task.Description, task.Status, task.Priority, task.Type,
            task.AssigneeId, task.CreatorId, canEdit, task.Version, task.Key);
}
