using Chat.Storage.Documents;
using Marten;
using Marten.Patching;

namespace Chat.Storage.Commands;

public record DeleteMessageParameters(string MessageId, string DeleterId, DateTimeOffset DeletedAt);

public abstract record DeleteMessageResult
{
    public record Applied : DeleteMessageResult;

    public record Ignored : DeleteMessageResult;

    public record NotFound : DeleteMessageResult;

    public record NotAllowed : DeleteMessageResult;

    public record Expired : DeleteMessageResult;
}

public delegate Task<DeleteMessageResult> DeleteMessage(
    IDocumentSession session,
    DeleteMessageParameters parameters,
    CancellationToken ct);

public class DeleteMessageCommand
{
    public async Task<DeleteMessageResult> Execute(
        IDocumentSession session,
        DeleteMessageParameters parameters,
        CancellationToken ct)
    {
        var message = await session.LoadAsync<MessageDocument>(parameters.MessageId, ct);
        if (message is null)
            return new DeleteMessageResult.NotFound();
        if (message.Kind == MessageKinds.Call)
            return new DeleteMessageResult.NotAllowed();
        if (message.SenderId != parameters.DeleterId)
            return new DeleteMessageResult.NotAllowed();
        if (message.IsDeleted)
            return new DeleteMessageResult.Ignored();
        if (!MessageEditWindow.IsOpen(message.CreatedAt, parameters.DeletedAt))
            return new DeleteMessageResult.Expired();

        session.Insert(MessageRevisions.Snapshot(message));
        session.Store(message with
        {
            Content = string.Empty,
            IsDeleted = true,
            DeletedAt = parameters.DeletedAt,
            Version = message.Version + 1,
            RevisionId = MessageRevisions.NewRevisionId()
        });

        var conversation = await session.LoadAsync<ConversationDocument>(message.ConversationId, ct);
        if (conversation is null)
            return new DeleteMessageResult.Applied();

        MessageRevisions.SetPreviewWhereLatest(session, conversation, message.Id, string.Empty);

        var recipientChannelId = UserChannelDocument.CreateId(
            MessageRevisions.PeerOf(conversation, message.SenderId), message.SenderId);
        session.Patch<UserChannelDocument>(channel =>
                channel.Id == recipientChannelId &&
                (channel.LastReadMessageId == null || channel.LastReadMessageId.CompareTo(message.Id) < 0) &&
                channel.TotalUnreadMessages > 0)
            .Increment(channel => channel.TotalUnreadMessages, -1);

        return new DeleteMessageResult.Applied();
    }
}
