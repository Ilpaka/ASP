using Microsoft.AspNetCore.Identity;

namespace Kanban.Data;

public sealed class AppUser : IdentityUser
{
    public string Name { get; set; } = "";
    public ICollection<Project> CreatedProjects { get; } = new List<Project>();
    public ICollection<ProjectMember> Memberships { get; } = new List<ProjectMember>();
    public ICollection<WorkItem> CreatedTasks { get; } = new List<WorkItem>();
    public ICollection<WorkItem> AssignedTasks { get; } = new List<WorkItem>();
    public ICollection<TaskComment> Comments { get; } = new List<TaskComment>();
}

public sealed class Project
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Key { get; set; } = "";
    public int NextIssueNumber { get; set; } = 1;
    public string CreatorId { get; set; } = "";
    public AppUser Creator { get; set; } = null!;
    public ICollection<Board> Boards { get; } = new List<Board>();
    public ICollection<ProjectMember> Members { get; } = new List<ProjectMember>();
}

public sealed class ProjectMember
{
    public string ProjectId { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Role { get; set; } = "";
    public Project Project { get; set; } = null!;
    public AppUser User { get; set; } = null!;
}

public sealed class Board
{
    public string Id { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Name { get; set; } = "";
    public Project Project { get; set; } = null!;
    public ICollection<Sprint> Sprints { get; } = new List<Sprint>();
    public ICollection<WorkItem> Tasks { get; } = new List<WorkItem>();
}

public sealed class Sprint
{
    public string Id { get; set; } = "";
    public string BoardId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string Status { get; set; } = "planned";
    public int Version { get; set; } = 1;
    public Board Board { get; set; } = null!;
    public ICollection<WorkItem> Tasks { get; } = new List<WorkItem>();
}

public sealed class WorkItem
{
    public string Id { get; set; } = "";
    public string BoardId { get; set; } = "";
    public string? SprintId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = "todo";
    public string Priority { get; set; } = "medium";
    public string Type { get; set; } = "task";
    public string? AssigneeId { get; set; }
    public string CreatorId { get; set; } = "";
    public string Key { get; set; } = "";
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Board Board { get; set; } = null!;
    public Sprint? Sprint { get; set; }
    public AppUser Creator { get; set; } = null!;
    public AppUser? Assignee { get; set; }
    public ICollection<TaskComment> Comments { get; } = new List<TaskComment>();
}

public sealed class TaskComment
{
    public string Id { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string AuthorId { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public WorkItem Task { get; set; } = null!;
    public AppUser Author { get; set; } = null!;
}

public sealed class CreationReceipt
{
    public string UserId { get; set; } = "";
    public string Scope { get; set; } = "";
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public string ResponseJson { get; set; } = "";
}
