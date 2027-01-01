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
        if (!options.Value.IsConfigured)
            return;

        await using var session = store.QuerySession();
        var channel = await session.LoadAsync<UserChannelDocument>(
            UserChannelDocument.CreateId(call.CalleeId, call.CallerId), ct);
        if (channel?.State == ChannelState.Muted)
            return;

        var subscriptions = await listPushSubscriptions(
            session, new ListPushSubscriptionsParameters(call.CalleeId), ct);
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

    public async Task<bool> HasSubscriptionsAsync(string userId, CancellationToken ct)
    {
        await using var session = store.QuerySession();
        return (await listPushSubscriptions(session, new ListPushSubscriptionsParameters(userId), ct)).Count > 0;
    }

    private sealed record CallPushPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("conversation_id")] string ConversationId,
        [property: JsonPropertyName("call_id")] string CallId,
        [property: JsonPropertyName("sender_id")] string SenderId,
        [property: JsonPropertyName("sender_name")] string SenderName,
        [property: JsonPropertyName("preview")] string Preview);
}
