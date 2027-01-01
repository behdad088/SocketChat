using System.Text.Json.Serialization;

namespace Chat.Messaging;

public sealed record MessageCreatedEvent(
    [property: JsonPropertyName("message_id")] string MessageId,
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("sender_id")] string SenderId,
    [property: JsonPropertyName("recipient_id")] string RecipientId,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("replied_to")] string? RepliedTo,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("call")] CallDetails? Call = null) : IChatEvent
{
    public static string CloudEventType => "com.socketchat.chat.message.created";
    public static string ExchangeName => "chat.message.created";
}

public sealed record CallDetails(
    [property: JsonPropertyName("call_id")] string CallId,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("duration_seconds")] int? DurationSeconds);
