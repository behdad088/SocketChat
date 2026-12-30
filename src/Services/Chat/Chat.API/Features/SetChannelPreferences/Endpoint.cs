using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Features.SetChannelPreferences;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Commands.SetChannelPreferences setChannelPreferences,
    GetChannel getChannel,
    GetUserSettings getUserSettings,
    IHubContext<ChatHub, IChatClient> hub,
    ILogger<Endpoint> logger) : Endpoint<Request, ChannelStateResponse>
{
    public override void Configure()
    {
        Patch("/chat/channels/{PeerUserId}");
        Policies(ChatPolicies.CanRead, ChatPolicies.CanWrite);
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        ChannelState? state = ChannelStates.TryParse(req.State, out var parsed) ? parsed : null;

        await using var session = store.LightweightSession();
        var result = await setChannelPreferences(
            session, new SetChannelPreferencesParameters(caller, req.PeerUserId, state, req.IsPinned), ct);
        if (result is SetChannelPreferencesResult.NotFound)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await session.SaveChangesAsync(ct);

        var channel = ((GetChannelResult.Success)await getChannel(
            session, new GetChannelParameters(caller, req.PeerUserId), ct)).Channel;
        await hub.TryNotifyChannelUpdatedAsync(channel, logger);
        var receipts = await ReadReceipts.LoadAsync(session, getUserSettings, caller, [req.PeerUserId], ct);
        await Send.OkAsync(ChannelStateResponse.From(channel, receipts.VisiblePosition(req.PeerUserId)), ct);
    }
}
