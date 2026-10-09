using Chat.Storage.Documents;
using Marten;
using Marten.Patching;

namespace Chat.Storage.Commands;

internal static class MessageRevisions
{
    // Minted at write time rather than from the caller's timestamp: the catch-up's 60-second window
    // assumes a revision is saved soon after it is minted.
    public static string NewRevisionId() => Ulid.NewUlid().ToString();

    public static MessageVersionDocument Snapshot(MessageDocument message) => new()
    {
        Id = MessageVersionDocument.CreateId(message.Id, message.Version),
        ConversationId = message.ConversationId,
        SenderId = message.SenderId,
        Content = message.Content,
        RepliedTo = message.RepliedTo,
        CreatedAt = message.CreatedAt,
        UpdatedAt = message.UpdatedAt,
        IsEdited = message.IsEdited,
        Version = message.Version
    };

    public static void SetPreviewWhereLatest(
        IDocumentSession session, ConversationDocument conversation, string messageId, string preview)
    {
        foreach (var userId in conversation.Participants)
        {
            var channelId = UserChannelDocument.CreateId(userId, PeerOf(conversation, userId));
            session.Patch<UserChannelDocument>(channel => channel.Id == channelId && channel.LastMessageId == messageId)
                .Set(channel => channel.LatestMessageBody, preview);
        }
    }

    public static string PeerOf(ConversationDocument conversation, string userId) =>
        conversation.Participants.Single(participant => participant != userId);
}
