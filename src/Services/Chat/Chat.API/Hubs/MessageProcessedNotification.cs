namespace Chat.Api.Hubs;

public sealed record MessageProcessedNotification(
    string MessageId,
    string ConversationId,
    string Status,
    string? Reason);
