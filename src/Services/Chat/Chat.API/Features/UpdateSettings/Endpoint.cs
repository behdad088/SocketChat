using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Features.UpdateSettings;

public class Endpoint(
    IDocumentStore store,
    SetReadReceipts setReadReceipts,
    ListConversationPeers listConversationPeers,
    GetUserSettings getUserSettings,
    IHubContext<ChatHub, IChatClient> hub,
    ILogger<Endpoint> logger) : Endpoint<Request, SettingsResponse>
{
    public override void Configure()
    {
        Put("/chat/settings");
        Policies(ChatPolicies.CanRead, ChatPolicies.CanWrite);
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        await using (var session = store.QuerySession())
        {
            if (await session.LoadAsync<ProfileDocument>(caller, ct) is { IsDeleted: true })
            {
                await Send.ForbiddenAsync(ct);
                return;
            }
        }

        var readReceipts = req.ReadReceipts!.Value;
        var attempt = await WriteConflictRetry.RunAsync(
            store, session => setReadReceipts(session, new SetReadReceiptsParameters(caller, readReceipts), ct), ct);
        if (attempt is WriteAttempt<SetReadReceiptsResult>.Conflicted)
        {
            await Send.ResultAsync(TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Conflict",
                detail: "The settings could not be saved. Try again."));
            return;
        }

        // Checked again after the commit: an account deletion that committed after the first check didn't see this
        // document.
        await using (var session = store.LightweightSession())
        {
            if (await session.LoadAsync<ProfileDocument>(caller, ct) is { IsDeleted: true })
            {
                session.Delete<UserSettingsDocument>(caller);
                await session.SaveChangesAsync(ct);
                await Send.ForbiddenAsync(ct);
                return;
            }
        }

        if (attempt is WriteAttempt<SetReadReceiptsResult>.Saved { Value: SetReadReceiptsResult.Applied })
        {
            try
            {
                await hub.Clients.User(caller).SettingsUpdated(new SettingsNotification(readReceipts));
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not push SettingsUpdated to user {UserId}", caller);
            }

            await TryRevealOrHideReadPositionsAsync(caller, ct);
        }

        await Send.OkAsync(new SettingsResponse(readReceipts), ct);
    }

    // Open clients on both sides of each conversation update without a reload.
    private async Task TryRevealOrHideReadPositionsAsync(string caller, CancellationToken ct)
    {
        try
        {
            await using var session = store.QuerySession();
            var peers = await listConversationPeers(session, new ListConversationPeersParameters(caller), ct);
            if (peers.Count == 0)
                return;

            var receipts = await ReadReceipts.LoadAsync(session, getUserSettings, caller, peers, ct);
            var callerRows = await session.LoadManyAsync<UserChannelDocument>(
                ct, peers.Select(peer => UserChannelDocument.CreateId(caller, peer)).ToArray());
            foreach (var row in callerRows)
            {
                var callerPosition = receipts.BothOn(row.PeerUserId) ? row.LastReadMessageId : null;
                await hub.Clients.User(row.PeerUserId).ReadReceipt(
                    new ReadReceiptNotification(row.ConversationId, caller, callerPosition));
                var peerPosition = receipts.VisiblePosition(row.PeerUserId);
                await hub.Clients.User(caller).ReadReceipt(
                    new ReadReceiptNotification(row.ConversationId, row.PeerUserId, peerPosition));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not push read positions after user {UserId} changed settings", caller);
        }
    }
}
