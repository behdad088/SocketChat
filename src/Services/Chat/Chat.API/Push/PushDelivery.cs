using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;

namespace Chat.Api.Push;

// Sends one payload to each of a user's subscriptions and deletes the ones the push service says are gone. A failed
// send is logged: push is best effort.
public sealed class PushDelivery(
    IDocumentStore store,
    DeletePushSubscription deletePushSubscription,
    IWebPushSender sender,
    ILogger<PushDelivery> logger)
{
    public Task SendAsync(
        string recipientId,
        IReadOnlyList<PushSubscriptionDocument> subscriptions,
        string payload,
        PushMessageOptions options,
        CancellationToken ct) =>
        Task.WhenAll(subscriptions.Select(subscription => SendAsync(subscription, recipientId, payload, options, ct)));

    private async Task SendAsync(
        PushSubscriptionDocument subscription,
        string recipientId,
        string payload,
        PushMessageOptions options,
        CancellationToken ct)
    {
        try
        {
            var result = await sender.SendAsync(subscription, payload, options, ct);
            if (result != PushSendResult.Gone)
                return;

            await using var session = store.LightweightSession();
            deletePushSubscription(session, new DeletePushSubscriptionParameters(subscription.Endpoint, recipientId));
            await session.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not push to subscription {SubscriptionId}", subscription.Id);
        }
    }
}
