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
    DateTimeOffset? DeletedAt)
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
        null);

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
        message.DeletedAt);
}

public sealed record ReactionNotification(string UserId, string Emoji, DateTimeOffset CreatedAt);
