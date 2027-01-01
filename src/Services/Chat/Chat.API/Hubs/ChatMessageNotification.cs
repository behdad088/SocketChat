using Chat.Messaging;
using Chat.Storage.Documents;

namespace Chat.Api.Hubs;

public sealed record ChatMessageNotification(
    string Id,
    string? RevisionId,
    string ConversationId,
    string SenderId,
    string Content,
    string? RepliedTo,
    IReadOnlyList<ReactionNotification> Reactions,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    bool IsEdited,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    string Kind,
    CallNotification? Call)
{
    public static ChatMessageNotification From(MessageCreatedEvent message) => new(
        message.MessageId,
        null,
        message.ConversationId,
        message.SenderId,
        message.Content,
        message.RepliedTo,
        [],
        message.CreatedAt,
        null,
        false,
        false,
        null,
        message.Kind ?? Features.MessageResponse.TextKind,
        message.Call is null
            ? null
            : new CallNotification(message.Call.CallId, message.Call.Outcome, message.Call.DurationSeconds));

    public static ChatMessageNotification From(MessageDocument message) => new(
        message.Id,
        message.RevisionId,
        message.ConversationId,
        message.SenderId,
        message.Content,
        message.RepliedTo,
        (message.Reactions ?? []).Select(r => new ReactionNotification(r.UserId, r.Emoji, r.CreatedAt)).ToList(),
        message.CreatedAt,
        message.UpdatedAt,
        message.IsEdited,
        message.IsDeleted,
        message.DeletedAt,
        message.Kind ?? Features.MessageResponse.TextKind,
        message.Call is null
            ? null
            : new CallNotification(message.Call.CallId, message.Call.Outcome, message.Call.DurationSeconds));
}

public sealed record CallNotification(string CallId, string Outcome, int? DurationSeconds);

public sealed record ReactionNotification(string UserId, string Emoji, DateTimeOffset CreatedAt);
