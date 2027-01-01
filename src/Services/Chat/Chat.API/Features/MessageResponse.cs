using System.Text.Json.Serialization;
using Chat.Messaging;
using Chat.Storage.Documents;

namespace Chat.Api.Features;

public sealed record MessageResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("revision_id")] string? RevisionId,
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("sender_id")] string SenderId,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("replied_to")] string? RepliedTo,
    [property: JsonPropertyName("reactions")] IReadOnlyList<ReactionResponse> Reactions,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt,
    [property: JsonPropertyName("is_edited")] bool IsEdited,
    [property: JsonPropertyName("is_deleted")] bool IsDeleted,
    [property: JsonPropertyName("deleted_at")] DateTimeOffset? DeletedAt,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("call"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    CallResponse? Call)
{
    public const string TextKind = "text";

    public static MessageResponse From(MessageDocument message) => new(
        message.Id,
        message.RevisionId,
        message.ConversationId,
        message.SenderId,
        message.Content,
        message.RepliedTo,
        (message.Reactions ?? []).Select(r => new ReactionResponse(r.UserId, r.Emoji, r.CreatedAt)).ToList(),
        message.CreatedAt,
        message.UpdatedAt,
        message.IsEdited,
        message.IsDeleted,
        message.DeletedAt,
        message.Kind ?? TextKind,
        CallResponse.From(message.Call));
}

public sealed record CallResponse(
    [property: JsonPropertyName("call_id")] string CallId,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("duration_seconds")] int? DurationSeconds)
{
    public static CallResponse? From(CallRecord? call) =>
        call is null ? null : new CallResponse(call.CallId, call.Outcome, call.DurationSeconds);

    public static CallResponse? From(CallDetails? call) =>
        call is null ? null : new CallResponse(call.CallId, call.Outcome, call.DurationSeconds);
}

public sealed record ReactionResponse(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("emoji")] string Emoji,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt);
