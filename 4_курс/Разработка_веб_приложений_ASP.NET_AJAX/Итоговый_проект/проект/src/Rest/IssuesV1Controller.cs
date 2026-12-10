using System.ComponentModel.DataAnnotations;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanban.Rest;

[Route("api/v1/issues")]
public sealed class IssuesV1Controller(Db db, IAuthorizationService authorization, WorkspaceAccess access, BoardEvents events)
    : IssuesControllerBase<IssueV1>(db, authorization, access, events)
{
    protected override string Version => "v1";
    protected override IssueV1 ToDto(WorkItem issue) => IssueV1.From(issue);

    /// <summary>Возвращает список своих задач. Администратор видит все задачи.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IssueV1[]), StatusCodes.Status200OK)]
    public Task<ActionResult<IReadOnlyList<IssueV1>>> List(CancellationToken ct) => ListIssues(ct);

    /// <summary>Возвращает задачу по идентификатору.</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(IssueV1), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<IssueV1>> Get(string id, CancellationToken ct) => FindIssue(id, ct);

    /// <summary>Создаёт задачу на доске и возвращает Location.</summary>
    /// <remarks>Передайте один UUID в Idempotency-Key при повторной отправке после сетевого сбоя.</remarks>
    [HttpPost]
    [ProducesResponseType(typeof(IssueV1), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<IssueV1>> Create(CreateIssueInput input,
        [FromHeader(Name = "Idempotency-Key")] Guid? requestId, CancellationToken ct) => CreateIssue(input, requestId, ct);

    /// <summary>Заменяет название, описание, статус, приоритет и тип задачи.</summary>
    /// <remarks>Передайте текущий ETag ответа GET в заголовке If-Match (например, "1").</remarks>
    [HttpPut("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    public Task<IActionResult> Update(string id, IssueInput input,
        [FromHeader(Name = "If-Match"), Required] string ifMatch, CancellationToken ct) => UpdateIssue(id, input, ifMatch, ct);

    /// <summary>Удаляет задачу вместе с комментариями.</summary>
    /// <remarks>Передайте текущий ETag ответа GET в заголовке If-Match (например, "1").</remarks>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    public Task<IActionResult> Delete(string id,
        [FromHeader(Name = "If-Match"), Required] string ifMatch, CancellationToken ct) => DeleteIssue(id, ifMatch, ct);
}
