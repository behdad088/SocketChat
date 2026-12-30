using Chat.Api.Authentication;
using Chat.Api.Presence;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.GetPresence;

public class Endpoint(
    IDocumentStore store,
    GetProfiles getProfiles,
    IPresenceStore presenceStore,
    ILogger<Endpoint> logger) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/chat/presence");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var callerId = User.UserId();
        var requested = req.UserIds!;

        await using var session = store.QuerySession();
        var channels = await session.LoadManyAsync<UserChannelDocument>(
            ct, requested.Select(userId => UserChannelDocument.CreateId(callerId, userId)).ToArray());
        var peers = channels
            .Where(channel => channel.LastMessageId != null)
            .Select(channel => channel.PeerUserId)
            .ToHashSet();
        var visible = requested.Where(peers.Contains).ToList();
        if (visible.Count == 0)
        {
            await Send.OkAsync(new Response([]), ct);
            return;
        }

        var profiles = (await getProfiles(session, new GetProfilesParameters(visible), ct))
            .ToDictionary(profile => profile.Id);

        IReadOnlySet<string> online;
        try
        {
            online = await presenceStore.OnlineAmongAsync(visible);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read presence");
            await Send.ResultAsync(PresenceProblem.Unavailable());
            return;
        }

        // GetProfiles leaves out deleted profiles: a deleted user is shown offline with no last online time.
        var users = visible
            .Select(userId => profiles.GetValueOrDefault(userId) is { } profile
                ? new UserPresence(userId, online.Contains(userId), profile.LastOnline)
                : new UserPresence(userId, false, null))
            .ToList();
        await Send.OkAsync(new Response(users), ct);
    }
}
