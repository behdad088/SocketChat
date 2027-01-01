using System.Text.Json;
using System.Text.Json.Serialization;
using Chat.Api.Features;
using Chat.Api.Presence;
using Chat.Messaging;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.Extensions.Options;

namespace Chat.Api.Push;

// Push is best effort: nothing here fails or retries the consumer. A redelivered event may notify twice; the
// browser's notification tag (the conversation id) collapses the two.
public sealed class MessageNotifier(
    IDocumentStore store,
    GetProfiles getProfiles,
    ListPushSubscriptions listPushSubscriptions,
    DeletePushSubscription deletePushSubscription,
    IPresenceStore presenceStore,
    IWebPushSender sender,
    IOptions<WebPushOptions> options,
    ILogger<MessageNotifier> logger)
{
    public const int PreviewLength = 100;
    public const string MissedCallPreview = "📞 Missed voice call";

    private static readonly TimeSpan Ttl = TimeSpan.FromDays(1);

    public async Task NotifyAsync(MessageProcessedEvent @event, CancellationToken ct)
    {
        try
        {
            await NotifyRecipientAsync(@event, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not push message {MessageId}", @event.MessageId);
        }
    }

    private async Task NotifyRecipientAsync(MessageProcessedEvent @event, CancellationToken ct)
    {
        if (!options.Value.IsConfigured ||
            @event.Status != MessageProcessedStatus.Persisted ||
            @event.RecipientId is not { } recipientId)
            return;

        await using var session = store.QuerySession();
        var channel = await session.LoadAsync<UserChannelDocument>(
            UserChannelDocument.CreateId(recipientId, @event.SenderId), ct);
        if (channel is null || channel.State == ChannelState.Muted || await IsOnlineAsync(recipientId))
            return;

        var subscriptions = await listPushSubscriptions(session, new ListPushSubscriptionsParameters(recipientId), ct);
        if (subscriptions.Count == 0)
            return;

        var message = await session.LoadAsync<MessageDocument>(@event.MessageId, ct);
        if (message is null || message.IsDeleted)
            return;
        if (message.Kind == MessageKinds.Call && !CallOutcomes.CountsAsUnread(message.Call!.Outcome))
            return;

        var profile = (await getProfiles(session, new GetProfilesParameters([@event.SenderId]), ct)).SingleOrDefault();
        var payload = JsonSerializer.Serialize(new PushPayload(
            "message",
            @event.ConversationId,
            @event.MessageId,
            @event.SenderId,
            profile is null ? ProfileNames.DeletedUser : ProfileNames.DisplayName(profile),
            message.Kind == MessageKinds.Call ? MissedCallPreview
            : message.Content.Length <= PreviewLength ? message.Content
            : message.Content[..PreviewLength]));
        var pushOptions = new PushMessageOptions(Ttl, "high", @event.ConversationId);

        await Task.WhenAll(subscriptions.Select(subscription =>
            SendAsync(subscription, recipientId, payload, pushOptions, ct)));
    }

    // When presence can't be read the push is sent: a duplicate beats a missed notification.
    private async Task<bool> IsOnlineAsync(string userId)
    {
        try
        {
            return (await presenceStore.OnlineAmongAsync([userId])).Contains(userId);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read presence before pushing to user {UserId}", userId);
            return false;
        }
    }

    private async Task SendAsync(
        PushSubscriptionDocument subscription,
        string recipientId,
        string payload,
        PushMessageOptions pushOptions,
        CancellationToken ct)
    {
        try
        {
            var result = await sender.SendAsync(subscription, payload, pushOptions, ct);
            if (result != PushSendResult.Gone)
                return;

            await using var session = store.LightweightSession();
            deletePushSubscription(session, new DeletePushSubscriptionParameters(subscription.Endpoint, recipientId));
            await session.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not push message to subscription {SubscriptionId}", subscription.Id);
        }
    }

    private sealed record PushPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("conversation_id")] string ConversationId,
        [property: JsonPropertyName("message_id")] string MessageId,
        [property: JsonPropertyName("sender_id")] string SenderId,
        [property: JsonPropertyName("sender_name")] string SenderName,
        [property: JsonPropertyName("preview")] string Preview);
}
