using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Kanban.Workspace;

[Authorize]
public sealed class BoardHub(WorkspaceAccess access, ILogger<BoardHub> logger) : Hub
{
    private const string SubscriptionKey = "project";
    internal static string ProjectGroup(string projectId) => $"project:{projectId}";

    public override Task OnConnectedAsync()
    {
        logger.LogInformation("Workspace connection {ConnectionId} opened by {UserId}", Context.ConnectionId, Context.UserIdentifier);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("Workspace connection {ConnectionId} closed by {UserId}", Context.ConnectionId, Context.UserIdentifier);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task Subscribe(string projectId)
    {
        if (await access.RoleAsync(projectId, Context.User!, Context.ConnectionAborted) is null)
            throw new HubException("Нет доступа к проекту.");

        if (Context.Items.TryGetValue(SubscriptionKey, out var previous) && previous is string previousId)
        {
            if (previousId == projectId)
                return;
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ProjectGroup(previousId), Context.ConnectionAborted);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, ProjectGroup(projectId), Context.ConnectionAborted);
        Context.Items[SubscriptionKey] = projectId;
    }
}

public sealed class BoardEvents(IHubContext<BoardHub> hub, ILogger<BoardEvents> logger)
{
    public Task ProjectChanged(string projectId) => Publish(projectId, "ProjectChanged", projectId);

    public Task TaskChanged(string projectId, string taskId) => Publish(projectId, "TaskChanged", projectId, taskId);

    private async Task Publish(string projectId, string method, params object?[] arguments)
    {
        try
        {
            await hub.Clients.Group(BoardHub.ProjectGroup(projectId)).SendCoreAsync(method, arguments);
        }
        catch (Exception exception)
        {
            // A live update is advisory. The committed state remains readable through the API.
            logger.LogWarning(exception, "Could not publish {Event} in {ProjectId}", method, projectId);
        }
    }
}
