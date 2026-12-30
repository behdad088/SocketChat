namespace Chat.Api.Hubs;

public sealed record ReadReceiptNotification(string ConversationId, string ReaderId, string? LastReadMessageId);
