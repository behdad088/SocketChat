namespace Chat.Api.Hubs;

public interface IChatClient
{
    Task MessageProcessed(MessageProcessedNotification notification);

    Task ChannelUpdated(ChannelUpdatedNotification notification);

    Task MessageReceived(ChatMessageNotification notification);

    Task MessageUpdated(ChatMessageNotification notification);

    Task PresenceChanged(PresenceNotification notification);

    Task ReadReceipt(ReadReceiptNotification notification);

    Task SettingsUpdated(SettingsNotification notification);

    Task TypingChanged(TypingNotification notification);
}
