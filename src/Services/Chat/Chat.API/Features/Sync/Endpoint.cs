using Chat.Api.Authentication;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.Sync;

public class Endpoint(
    IDocumentStore store,
    GetMessageChanges getMessageChanges,
    IPendingMessageCache pendingCache,
    GetUserSettings getUserSettings,
    ILogger<Endpoint> logger) : Endpoint<Request, Response>
{
    public const int ChangesLimit = 100;

    public override void Configure()
    {
        Post("/chat/sync");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var callerId = User.UserId();
        var checkpoints = req.Conversations!;

        await using var session = store.QuerySession();
        var conversations = (await session.LoadManyAsync<ConversationDocument>(
                ct, checkpoints.Select(checkpoint => checkpoint.ConversationId).ToArray()))
            .Where(conversation => conversation.Participants.Contains(callerId))
            .ToDictionary(
                conversation => conversation.Id,
                conversation => conversation.Participants.First(participant => participant != callerId));
        var visible = checkpoints.Where(checkpoint => conversations.ContainsKey(checkpoint.ConversationId)).ToList();

        Dictionary<string, PendingMessages> pending;
        try
        {
            pending = await LoadPendingAsync(session, visible, ct);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read the pending-message cache for sync");
            await Send.ResultAsync(TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The pending-message cache is unavailable."));
            return;
        }

        // Read after the pending cache: a message saved in between is then in the changes, the pending list or both.
        var changes = (await getMessageChanges(
                session,
                new GetMessageChangesParameters(
                    visible.Select(c => new MessageCheckpoint(c.ConversationId, c.LastSeenId, c.LastSeenRevisionId))
                        .ToList(),
                    ChangesLimit),
                ct))
            .ToDictionary(change => change.ConversationId);

        var receipts = await ReadReceipts.LoadAsync(
            session, getUserSettings, callerId, visible.Select(c => conversations[c.ConversationId]).ToList(), ct);

        var response = checkpoints.Select(checkpoint =>
        {
            if (!conversations.TryGetValue(checkpoint.ConversationId, out var peerId))
                return new ConversationSync(checkpoint.ConversationId, ConversationSync.NotFound);

            var change = changes[checkpoint.ConversationId];
            var conversationPending = pending[checkpoint.ConversationId];
            var listed = change.NewMessages.Concat(change.ChangedMessages).Select(message => message.Id).ToHashSet();
            // A pending message saved after the checkpoint moved past its id is in neither list, and the client
            // still holds it as pending.
            var newMessages = change.NewMessages
                .Concat(conversationPending.Saved.Where(message => !listed.Contains(message.Id)))
                .OrderBy(message => message.Id, StringComparer.Ordinal);
            return new ConversationSync(
                checkpoint.ConversationId,
                ConversationSync.Ok,
                newMessages.Select(MessageResponse.From).ToList(),
                change.ChangedMessages.Select(MessageResponse.From).ToList(),
                conversationPending.Pending
                    .Where(message => !listed.Contains(message.MessageId))
                    .Select(message => new PendingMessageResponse(
                        message.MessageId, message.ConversationId, message.SenderId, message.Content,
                        message.RepliedTo, message.CreatedAt, message.Kind ?? MessageResponse.TextKind,
                        CallResponse.From(message.Call)))
                    .ToList(),
                change.IsComplete,
                receipts.VisiblePosition(peerId));
        }).ToList();

        await Send.OkAsync(new Response(response), ct);
    }

    private async Task<Dictionary<string, PendingMessages>> LoadPendingAsync(
        IQuerySession session, IReadOnlyList<Checkpoint> checkpoints, CancellationToken ct)
    {
        // The multiplexer pipelines concurrent commands, so this costs a couple of round trips, not two per conversation.
        var lists = await Task.WhenAll(checkpoints.Select(checkpoint => pendingCache.ListAsync(checkpoint.ConversationId)));
        var pending = checkpoints
            .Select((checkpoint, index) => (checkpoint.ConversationId, Messages: lists[index]))
            .ToDictionary(entry => entry.ConversationId, entry => entry.Messages);

        var pendingIds = pending.Values.SelectMany(messages => messages.Select(message => message.MessageId)).ToArray();
        var saved = pendingIds.Length == 0
            ? []
            : await session.LoadManyAsync<MessageDocument>(ct, pendingIds);
        var savedIds = saved.Select(message => message.Id).ToHashSet();
        return pending.ToDictionary(
            entry => entry.Key,
            entry => new PendingMessages(
                entry.Value.Where(message => !savedIds.Contains(message.MessageId)).ToList(),
                saved.Where(message => message.ConversationId == entry.Key).ToList()));
    }

    private sealed record PendingMessages(
        IReadOnlyList<MessageCreatedEvent> Pending, IReadOnlyList<MessageDocument> Saved);
}
