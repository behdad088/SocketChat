using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public static class ChannelUpdates
{
    public static async Task TryNotifyChannelUpdatedAsync(
        this IHubContext<ChatHub, IChatClient> hub, UserChannelDocument channel, ILogger logger)
    {
        try
        {
            await hub.Clients.User(channel.UserId).ChannelUpdated(ChannelUpdatedNotification.From(channel));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push ChannelUpdated for conversation {ConversationId}",
                channel.ConversationId);
        }
    }
}
