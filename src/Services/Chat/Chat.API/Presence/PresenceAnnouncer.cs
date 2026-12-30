using Chat.Api.Hubs;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Presence;

public sealed class PresenceAnnouncer(
    IDocumentStore store,
    ListConversationPeers listConversationPeers,
    IHubContext<ChatHub, IChatClient> hub)
{
    public async Task AnnounceAsync(string userId, bool isOnline, DateTimeOffset? lastOnline, CancellationToken ct)
    {
        IReadOnlyList<string> peers;
        await using (var session = store.QuerySession())
            peers = await listConversationPeers(session, new ListConversationPeersParameters(userId), ct);

        if (peers.Count == 0)
            return;

        await hub.Clients.Users(peers).PresenceChanged(new PresenceNotification(userId, isOnline, lastOnline));
    }
}
