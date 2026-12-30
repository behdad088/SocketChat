using Chat.Api.Authentication;
using Chat.Api.Presence;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.ListChannels;

public class Endpoint(
    IDocumentStore store,
    ListUserChannels listUserChannels,
    GetProfiles getProfiles,
    GetUserSettings getUserSettings,
    IPresenceStore presenceStore,
    ILogger<Endpoint> logger) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/chat/channels");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        ChatListCursor? after = null;
        if (req.Cursor is not null && ChannelCursor.TryDecode(req.Cursor, out var cursor))
            after = cursor;

        await using var session = store.QuerySession();
        var page = await listUserChannels(
            session, new ListUserChannelsParameters(User.UserId(), req.Archived, req.Limit, after), ct);
        var profiles = (await getProfiles(
                session, new GetProfilesParameters(page.Channels.Select(c => c.PeerUserId).Distinct().ToList()), ct))
            .ToDictionary(profile => profile.Id);

        var receipts = await ReadReceipts.LoadAsync(
            session, getUserSettings, User.UserId(), page.Channels.Select(c => c.PeerUserId).ToList(), ct);

        IReadOnlySet<string> online;
        try
        {
            online = await presenceStore.OnlineAmongAsync(profiles.Keys.ToList());
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read presence for the chat list");
            await Send.ResultAsync(PresenceProblem.Unavailable());
            return;
        }

        var items = page.Channels
            .Select(channel => ToItem(
                channel,
                profiles.GetValueOrDefault(channel.PeerUserId),
                online.Contains(channel.PeerUserId),
                receipts.VisiblePosition(channel.PeerUserId)))
            .ToList();
        await Send.OkAsync(new Response(items, page.Next is null ? null : ChannelCursor.Encode(page.Next)), ct);
    }

    private static ChannelItem ToItem(
        UserChannelDocument channel, ProfileDocument? profile, bool isOnline, string? peerLastRead) => new(
        channel.ConversationId,
        ToPeer(channel.PeerUserId, profile, isOnline),
        ChannelStates.ToName(channel.State),
        channel.IsPinned,
        channel.LastReadMessageId,
        channel.LastMessageId,
        channel.LastMessageAt,
        channel.LatestMessageBody,
        channel.TotalUnreadMessages,
        peerLastRead);

    private static Peer ToPeer(string userId, ProfileDocument? profile, bool isOnline) => profile is null
        ? new Peer(userId, null, ProfileNames.DeletedUser, null, true, false, null)
        : new Peer(
            userId,
            profile.Username,
            ProfileNames.DisplayName(profile),
            profile.ProfilePicture,
            false,
            isOnline,
            profile.LastOnline);
}
