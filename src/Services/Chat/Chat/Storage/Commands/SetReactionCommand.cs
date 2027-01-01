using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record SetReactionParameters(string MessageId, string UserId, string Emoji, DateTimeOffset ReactedAt);

public abstract record SetReactionResult
{
    public record Applied : SetReactionResult;

    public record Ignored : SetReactionResult;

    public record NotFound : SetReactionResult;

    public record NotAllowed : SetReactionResult;

    public record Deleted : SetReactionResult;
}

public delegate Task<SetReactionResult> SetReaction(
    IDocumentSession session,
    SetReactionParameters parameters,
    CancellationToken ct);

public class SetReactionCommand
{
    public async Task<SetReactionResult> Execute(
        IDocumentSession session,
        SetReactionParameters parameters,
        CancellationToken ct)
    {
        var message = await session.LoadAsync<MessageDocument>(parameters.MessageId, ct);
        if (message is null)
            return new SetReactionResult.NotFound();
        if (message.Kind == MessageKinds.Call)
            return new SetReactionResult.NotAllowed();
        if (message.IsDeleted)
            return new SetReactionResult.Deleted();

        var conversation = await session.LoadAsync<ConversationDocument>(message.ConversationId, ct);
        if (conversation is null || !conversation.Participants.Contains(parameters.UserId))
            return new SetReactionResult.NotAllowed();

        var reactions = message.Reactions ?? [];
        if (reactions.Any(reaction => reaction.UserId == parameters.UserId && reaction.Emoji == parameters.Emoji))
            return new SetReactionResult.Ignored();

        // MessageDocument uses optimistic concurrency, so a reaction or edit saved after the load above
        // fails this save, and the caller retries.
        session.Store(message with
        {
            Reactions =
            [
                ..reactions.Where(reaction => reaction.UserId != parameters.UserId),
                new UserReaction { UserId = parameters.UserId, Emoji = parameters.Emoji, CreatedAt = parameters.ReactedAt }
            ],
            RevisionId = MessageRevisions.NewRevisionId()
        });

        return new SetReactionResult.Applied();
    }
}
