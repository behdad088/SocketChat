using System.Text.Json.Serialization;

namespace Chat.Api.Features.Sync;

public sealed class Request
{
    [JsonPropertyName("conversations")]
    public List<Checkpoint>? Conversations { get; init; }
}

public sealed record Checkpoint(
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("last_seen_id")] string LastSeenId,
    [property: JsonPropertyName("last_seen_revision_id")] string? LastSeenRevisionId);

public sealed record Response(
    [property: JsonPropertyName("conversations")] IReadOnlyList<ConversationSync> Conversations);

public sealed record ConversationSync(
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("new_messages"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<MessageResponse>? NewMessages = null,
    [property: JsonPropertyName("changed_messages"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<MessageResponse>? ChangedMessages = null,
    [property: JsonPropertyName("pending_messages"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<PendingMessageResponse>? PendingMessages = null,
    [property: JsonPropertyName("is_complete"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? IsComplete = null,
    [property: JsonPropertyName("peer_last_read_message_id"),
               JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PeerLastReadMessageId = null)
{
    public const string Ok = "ok";
    public const string NotFound = "not_found";
}

public sealed record PendingMessageResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("sender_id")] string SenderId,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("replied_to")] string? RepliedTo,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("call"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    CallResponse? Call);
