using Chat.Api.Authentication;
using Chat.Api.Presence;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.GetChannelByConversation;

public class Endpoint(
    IDocumentStore store,
    GetConversation getConversation,
    GetChannel getChannel,
    GetProfiles getProfiles,
    GetUserSettings getUserSettings,
    IPresenceStore presenceStore,
    ILogger<Endpoint> logger) : Endpoint<Request, ChannelItem>
{
    public override void Configure()
    {
        Get("/chat/conversations/{ConversationId}");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        await using var session = store.QuerySession();
        if (await getConversation(session, new GetConversationParameters(req.ConversationId), ct)
                is not GetConversationResult.Success { Conversation: var conversation } ||
            !conversation.Participants.Contains(caller) ||
            conversation.Participants.FirstOrDefault(participant => participant != caller) is not { } peer ||
            await getChannel(session, new GetChannelParameters(caller, peer), ct)
                is not GetChannelResult.Success { Channel: var channel })
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var profile = (await getProfiles(session, new GetProfilesParameters([peer]), ct)).SingleOrDefault();
        var receipts = await ReadReceipts.LoadAsync(session, getUserSettings, caller, [peer], ct);

        bool isOnline;
        try
        {
            isOnline = profile is not null && (await presenceStore.OnlineAmongAsync([peer])).Contains(peer);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(
                exception, "Could not read presence for conversation {ConversationId}", req.ConversationId);
            await Send.ResultAsync(PresenceProblem.Unavailable());
            return;
        }

        await Send.OkAsync(ChannelItems.ToItem(channel, profile, isOnline, receipts.VisiblePosition(peer)), ct);
    }
}
