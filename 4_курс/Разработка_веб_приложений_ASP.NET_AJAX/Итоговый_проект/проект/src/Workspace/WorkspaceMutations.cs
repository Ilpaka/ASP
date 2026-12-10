using System.Security.Cryptography;
using System.Text.Json;
using Kanban.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Workspace;

public sealed class WorkspaceMutations(Db db)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Every SQLite mutation takes the writer reservation before reading its preconditions.
    // The creation receipt commits together with the resource and preserves the original response.
    public async Task<(bool Replayed, string Json)> CreateAsync<T>(
        string userId, string scope, Guid requestId, object request, Func<Task<T>> create, CancellationToken ct, Func<Task>? authorize = null)
    {
        if (requestId == Guid.Empty)
            throw new WorkspaceException(400, "Укажите уникальный идентификатор запроса.");

        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions)));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (authorize is not null)
            await authorize();

        var receipt = await db.CreationReceipts.FindAsync([userId, scope, requestId], ct);
        if (receipt is not null)
        {
            if (receipt.Fingerprint != fingerprint)
                throw new WorkspaceException(409, "Этот идентификатор уже использован для другого запроса.");
            return (true, receipt.ResponseJson);
        }

        var dto = await create();
        var json = JsonSerializer.Serialize(dto, JsonOptions);
        db.CreationReceipts.Add(new CreationReceipt
        {
            UserId = userId,
            Scope = scope,
            RequestId = requestId,
            Fingerprint = fingerprint,
            ResponseJson = json
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (false, json);
    }
}

public sealed class WorkspaceException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
