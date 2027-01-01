using Chat.Api.Hubs;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Calls;

public sealed record CallEntry(
    string MessageId,
    string ConversationId,
    string CallerId,
    string CalleeId,
    string CallId,
    string Outcome,
    int? DurationSeconds,
    DateTimeOffset CreatedAt);

// A failed add or publish throws, so the caller retries with the same MessageId; the EventProcessor saves it once.
public sealed class CallEntryPublisher(
    IPendingMessageCache pendingCache,
    IChatEventPublisher publisher,
    IHubContext<ChatHub, IChatClient> hub,
    ILogger<CallEntryPublisher> logger)
{
    public async Task PublishAsync(CallEntry entry, CancellationToken ct)
    {
        var message = new MessageCreatedEvent(
            entry.MessageId, entry.ConversationId, entry.CallerId, entry.CalleeId, "", null, entry.CreatedAt,
            MessageKinds.Call, new CallDetails(entry.CallId, entry.Outcome, entry.DurationSeconds));

        await pendingCache.AddAsync(message);
        await publisher.PublishAsync(message, CancellationToken.None);

        try
        {
            await pendingCache.PublishSucceededAsync(message.ConversationId, message.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not mark call entry {MessageId} published", message.MessageId);
        }

        try
        {
            await hub.Clients.Users([entry.CallerId, entry.CalleeId])
                .MessageReceived(ChatMessageNotification.From(message));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push MessageReceived for call entry {MessageId}", message.MessageId);
        }
    }
}
