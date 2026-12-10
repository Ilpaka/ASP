using System.ComponentModel.DataAnnotations;
using Kanban.Data;

namespace Kanban.Rest;

public class IssueInput
{
    [Required, StringLength(120, MinimumLength = 2)]
    public string Title { get; init; } = "";

    [StringLength(3000)]
    public string? Description { get; init; }

    [Required, RegularExpression("todo|inProgress|review|done")]
    public string Status { get; init; } = "";

    [Required, RegularExpression("low|medium|high|urgent")]
    public string Priority { get; init; } = "";

    [Required, RegularExpression("task|bug|story")]
    public string Type { get; init; } = "";
}

public sealed class CreateIssueInput : IssueInput
{
    [Required, StringLength(100)]
    public string BoardId { get; init; } = "";
}

public record IssueV1(string Id, string Key, string BoardId, string OwnerId, string Title, string Description,
    string Status, string Priority, string Type, DateTimeOffset CreatedAt, int Version)
{
    internal static IssueV1 From(WorkItem issue) => new(issue.Id, issue.Key, issue.BoardId, issue.CreatorId,
        issue.Title, issue.Description, issue.Status, issue.Priority, issue.Type, issue.CreatedAt, issue.Version);
}

public sealed record IssueAssignee(string Id, string Name);

public sealed record IssueV2(string Id, string Key, string BoardId, string OwnerId, string Title, string Description,
    string Status, string Priority, string Type, DateTimeOffset CreatedAt, int Version, IssueAssignee? Assignee, string? SprintId)
    : IssueV1(Id, Key, BoardId, OwnerId, Title, Description, Status, Priority, Type, CreatedAt, Version)
{
    internal new static IssueV2 From(WorkItem issue) => new(issue.Id, issue.Key, issue.BoardId, issue.CreatorId,
        issue.Title, issue.Description, issue.Status, issue.Priority, issue.Type, issue.CreatedAt, issue.Version,
        issue.Assignee is null ? null : new IssueAssignee(issue.Assignee.Id, issue.Assignee.Name), issue.SprintId);
}
