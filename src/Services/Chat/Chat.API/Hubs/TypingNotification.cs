namespace Chat.Api.Hubs;

public sealed record TypingNotification(string ConversationId, string UserId, bool IsTyping);
