using System.Text.Json;
using System.Text.Json.Serialization;
using Chat.Api.Features;
using Chat.Api.Push;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.Extensions.Options;

namespace Chat.Api.Calls;

// Sent whatever the callee's presence says: a frozen phone tab still counts as online, which is why the referee pushes
// only when no tab acknowledged the ring in time.
public sealed class CallNotifier(
    IDocumentStore store,
    GetProfiles getProfiles,
    ListPushSubscriptions listPushSubscriptions,
    PushDelivery delivery,
    IOptions<WebPushOptions> options)
{
    public const string IncomingCallPreview = "📞 Incoming voice call";

    // Equal to the ring deadline, so a late push can't announce a call that has stopped ringing.
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(45);

    public async Task NotifyIncomingAsync(CallState call, CancellationToken ct)
    {
        await using var session = store.QuerySession();
        var subscriptions = await SubscriptionsToNotifyAsync(session, call.CalleeId, call.CallerId, ct);
        if (subscriptions.Count == 0)
            return;

        var profile = (await getProfiles(session, new GetProfilesParameters([call.CallerId]), ct)).SingleOrDefault();
        var payload = JsonSerializer.Serialize(new CallPushPayload(
            "call",
            call.ConversationId,
            call.CallId,
            call.CallerId,
            profile is null ? ProfileNames.DeletedUser : ProfileNames.DisplayName(profile),
            IncomingCallPreview));
        await delivery.SendAsync(
            call.CalleeId, subscriptions, payload, new PushMessageOptions(Ttl, "high", call.ConversationId), ct);
    }

    public async Task<bool> CanNotifyAsync(string calleeId, string callerId, CancellationToken ct)
    {
        await using var session = store.QuerySession();
        return (await SubscriptionsToNotifyAsync(session, calleeId, callerId, ct)).Count > 0;
    }

    private async Task<IReadOnlyList<PushSubscriptionDocument>> SubscriptionsToNotifyAsync(
        IQuerySession session, string calleeId, string callerId, CancellationToken ct)
    {
        if (!options.Value.IsConfigured)
            return [];

        var channel = await session.LoadAsync<UserChannelDocument>(
            UserChannelDocument.CreateId(calleeId, callerId), ct);
        if (channel?.State == ChannelState.Muted)
            return [];

        return await listPushSubscriptions(session, new ListPushSubscriptionsParameters(calleeId), ct);
    }

    private sealed record CallPushPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("conversation_id")] string ConversationId,
        [property: JsonPropertyName("call_id")] string CallId,
        [property: JsonPropertyName("sender_id")] string SenderId,
        [property: JsonPropertyName("sender_name")] string SenderName,
        [property: JsonPropertyName("preview")] string Preview);
}
