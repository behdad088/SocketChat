using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record EditMessageParameters(string MessageId, string EditorId, string Content, DateTimeOffset EditedAt);

public abstract record EditMessageResult
{
    public record Applied : EditMessageResult;

    public record NotFound : EditMessageResult;

    public record NotAllowed : EditMessageResult;

    public record Deleted : EditMessageResult;

    public record Expired : EditMessageResult;
}

public delegate Task<EditMessageResult> EditMessage(
    IDocumentSession session,
    EditMessageParameters parameters,
    CancellationToken ct);

public class EditMessageCommand
{
    public async Task<EditMessageResult> Execute(
        IDocumentSession session,
        EditMessageParameters parameters,
        CancellationToken ct)
    {
        var message = await session.LoadAsync<MessageDocument>(parameters.MessageId, ct);
        if (message is null)
            return new EditMessageResult.NotFound();
        if (message.Kind == MessageKinds.Call)
            return new EditMessageResult.NotAllowed();
        if (message.SenderId != parameters.EditorId)
            return new EditMessageResult.NotAllowed();
        if (message.IsDeleted)
            return new EditMessageResult.Deleted();
        if (!MessageEditWindow.IsOpen(message.CreatedAt, parameters.EditedAt))
            return new EditMessageResult.Expired();

        // Two writers that loaded the same version insert the same snapshot id, so the second
        // SaveChangesAsync fails with DocumentAlreadyExistsException and the caller retries.
        session.Insert(MessageRevisions.Snapshot(message));
        session.Store(message with
        {
            Content = parameters.Content,
            Version = message.Version + 1,
            IsEdited = true,
            UpdatedAt = parameters.EditedAt,
            RevisionId = MessageRevisions.NewRevisionId()
        });

        var conversation = await session.LoadAsync<ConversationDocument>(message.ConversationId, ct);
        if (conversation is not null)
            MessageRevisions.SetPreviewWhereLatest(
                session, conversation, message.Id, PersistMessageCommand.Preview(parameters.Content));

        return new EditMessageResult.Applied();
    }
}
