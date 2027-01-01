using System.Globalization;
using Chat.Storage.Documents;
using Marten;
using Marten.Patching;

namespace Chat.Storage.Commands;

public record PersistMessageParameters(
    string MessageId,
    string ConversationId,
    string SenderId,
    string Content,
    string? RepliedTo,
    DateTimeOffset CreatedAt,
    CallRecord? Call = null);

public abstract record PersistMessageResult
{
    public record Persisted : PersistMessageResult;

    public record Duplicate : PersistMessageResult;

    public record NotFound : PersistMessageResult;

    public record NotAllowed : PersistMessageResult;
}

public delegate Task<PersistMessageResult> PersistMessage(
    IDocumentSession session,
    PersistMessageParameters parameters,
    CancellationToken ct);

public class PersistMessageCommand
{
    public const int PreviewLength = 200;

    public async Task<PersistMessageResult> Execute(
        IDocumentSession session,
        PersistMessageParameters parameters,
        CancellationToken ct)
    {
        var conversation = await session.LoadAsync<ConversationDocument>(parameters.ConversationId, ct);
        if (conversation is null)
            return new PersistMessageResult.NotFound();
        if (!conversation.Participants.Contains(parameters.SenderId))
            return new PersistMessageResult.NotAllowed();
        if (await session.LoadAsync<MessageDocument>(parameters.MessageId, ct) is not null)
            return new PersistMessageResult.Duplicate();

        var recipientId = conversation.Participants.Single(participant => participant != parameters.SenderId);
        if (await session.LoadAsync<ProfileDocument>(recipientId, ct) is { IsDeleted: true })
            return new PersistMessageResult.NotAllowed();

        // A concurrent redelivery of the same message makes SaveChangesAsync throw
        // DocumentAlreadyExistsException and roll back the patches below; its retry returns Duplicate.
        session.Insert(new MessageDocument
        {
            Id = parameters.MessageId,
            ConversationId = parameters.ConversationId,
            SenderId = parameters.SenderId,
            Content = parameters.Content,
            Kind = parameters.Call is null ? null : MessageKinds.Call,
            Call = parameters.Call,
            RepliedTo = parameters.RepliedTo,
            CreatedAt = parameters.CreatedAt,
            Version = 1
        });

        session.Patch<ConversationDocument>(stored =>
                stored.Id == parameters.ConversationId &&
                (stored.LastMessageId == null || stored.LastMessageId.CompareTo(parameters.MessageId) < 0))
            .Set(stored => stored.LastMessageId, parameters.MessageId)
            .Set(stored => stored.LastMessageAt, parameters.CreatedAt);

        var preview = Preview(parameters.Content);
        var latestCall = parameters.Call is null
            ? null
            : new CallPreview
            {
                CallerId = parameters.SenderId,
                Outcome = parameters.Call.Outcome,
                DurationSeconds = parameters.Call.DurationSeconds
            };
        var countsAsUnread = parameters.Call is null || CallOutcomes.CountsAsUnread(parameters.Call.Outcome);
        // Postgres locks rows in statement order, so every save that writes both channel rows patches them
        // in Participants order; a message saved alongside an edit or delete would otherwise deadlock.
        foreach (var userId in conversation.Participants)
        {
            var channelId = UserChannelDocument.CreateId(
                userId, userId == parameters.SenderId ? recipientId : parameters.SenderId);

            session.Patch<UserChannelDocument>(channel =>
                    channel.Id == channelId &&
                    (channel.LastMessageId == null || channel.LastMessageId.CompareTo(parameters.MessageId) < 0))
                .Set(channel => channel.LastMessageId, parameters.MessageId)
                .Set(channel => channel.LastMessageAt, parameters.CreatedAt)
                .Set(channel => channel.LatestMessageBody, preview)
                .Set(channel => channel.LatestCall, latestCall);

            session.Patch<UserChannelDocument>(channel =>
                    channel.Id == channelId && channel.State == ChannelState.Archived)
                .Set(channel => channel.State, ChannelState.Active);

            if (userId == recipientId && countsAsUnread)
                session.Patch<UserChannelDocument>(channel =>
                        channel.Id == channelId &&
                        (channel.LastReadMessageId == null || channel.LastReadMessageId.CompareTo(parameters.MessageId) < 0))
                    .Increment(channel => channel.TotalUnreadMessages);
        }

        return new PersistMessageResult.Persisted();
    }

    // Cut on text elements: a plain Substring can split an emoji and store a broken character.
    public static string Preview(string content)
    {
        var text = new StringInfo(content);
        return text.LengthInTextElements <= PreviewLength ? content : text.SubstringByTextElements(0, PreviewLength);
    }
}
