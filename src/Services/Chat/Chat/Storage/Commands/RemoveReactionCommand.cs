using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record RemoveReactionParameters(string MessageId, string UserId);

public abstract record RemoveReactionResult
{
    public record Applied : RemoveReactionResult;

    public record Ignored : RemoveReactionResult;

    public record NotFound : RemoveReactionResult;

    public record Deleted : RemoveReactionResult;
}

public delegate Task<RemoveReactionResult> RemoveReaction(
    IDocumentSession session,
    RemoveReactionParameters parameters,
    CancellationToken ct);

public class RemoveReactionCommand
{
    public async Task<RemoveReactionResult> Execute(
        IDocumentSession session,
        RemoveReactionParameters parameters,
        CancellationToken ct)
    {
        var message = await session.LoadAsync<MessageDocument>(parameters.MessageId, ct);
        if (message is null)
            return new RemoveReactionResult.NotFound();
        if (message.IsDeleted)
            return new RemoveReactionResult.Deleted();

        var reactions = message.Reactions ?? [];
        if (reactions.All(reaction => reaction.UserId != parameters.UserId))
            return new RemoveReactionResult.Ignored();

        var remaining = reactions.Where(reaction => reaction.UserId != parameters.UserId).ToArray();
        session.Store(message with
        {
            Reactions = remaining.Length == 0 ? null : remaining,
            RevisionId = MessageRevisions.NewRevisionId()
        });

        return new RemoveReactionResult.Applied();
    }
}
