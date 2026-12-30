using Chat.Api.Presence;

namespace Chat.Api.Hubs;

// Presence is best effort: a failure is logged and never stops a connection.
public sealed partial class ChatHub
{
    public override async Task OnConnectedAsync()
    {
        registry.Add(new PresenceConnection(CallerId, Context.ConnectionId));
        try
        {
            if (await presenceStore.ConnectAsync(CallerId, Context.ConnectionId))
                await presenceAnnouncer.AnnounceAsync(CallerId, true, null, Context.ConnectionAborted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not record user {UserId} coming online", CallerId);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Remove(Context.ConnectionId);
        try
        {
            await presenceStore.DisconnectAsync(CallerId, Context.ConnectionId);
        }
        catch (PresenceUnavailableException presenceException)
        {
            logger.LogWarning(presenceException, "Could not record user {UserId} disconnecting", CallerId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
