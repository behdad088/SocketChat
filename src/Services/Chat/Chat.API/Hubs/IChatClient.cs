namespace Chat.Api.Hubs;

public interface IChatClient
{
    Task MessageProcessed(MessageProcessedNotification notification);

    Task ChannelUpdated(ChannelUpdatedNotification notification);
}
