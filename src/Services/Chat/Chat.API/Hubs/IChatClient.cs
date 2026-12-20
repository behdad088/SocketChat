namespace Chat.Api.Hubs;

public interface IChatClient
{
    Task MessageProcessed(MessageProcessedNotification notification);
}
