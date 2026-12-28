using System.Text.Json.Serialization;

namespace Chat.Messaging;

public sealed record MessageProcessedEvent(
    [property: JsonPropertyName("message_id")] string MessageId,
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("sender_id")] string SenderId,
    [property: JsonPropertyName("recipient_id")] string? RecipientId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("processed_at")] DateTimeOffset ProcessedAt) : IChatEvent
{
    public static string CloudEventType => "com.socketchat.chat.message.processed";
    public static string ExchangeName => "chat.message.processed";
}

public static class MessageProcessedStatus
{
    public const string Persisted = "persisted";
    public const string Rejected = "rejected";
    public const string Failed = "failed";
}

public static class MessageRejectionReason
{
    public const string NotFound = "not_found";
    public const string NotAllowed = "not_allowed";
}
