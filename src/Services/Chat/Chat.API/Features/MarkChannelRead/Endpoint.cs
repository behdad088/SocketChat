using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Features.MarkChannelRead;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Commands.MarkChannelRead markChannelRead,
    GetChannel getChannel,
    GetUserSettings getUserSettings,
    IHubContext<ChatHub, IChatClient> hub,
    ILogger<Endpoint> logger) : Endpoint<Request, ChannelStateResponse>
{
    public override void Configure()
    {
        Post("/chat/channels/{PeerUserId}/read");
        Policies(ChatPolicies.CanRead, ChatPolicies.CanWrite);
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => markChannelRead(session, new MarkChannelReadParameters(caller, req.PeerUserId, req.MessageId!), ct),
            ct);

        switch (attempt)
        {
            case WriteAttempt<MarkChannelReadResult>.Saved { Value: MarkChannelReadResult.NotFound }:
                await Send.NotFoundAsync(ct);
                return;
            case WriteAttempt<MarkChannelReadResult>.Conflicted:
                await Send.ResultAsync(TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Conflict",
                    detail: "The read position could not be saved. Try again."));
                return;
        }

        await using var session = store.QuerySession();
        var channel = ((GetChannelResult.Success)await getChannel(
            session, new GetChannelParameters(caller, req.PeerUserId), ct)).Channel;
        var receipts = await ReadReceipts.LoadAsync(session, getUserSettings, caller, [req.PeerUserId], ct);
        if (attempt is WriteAttempt<MarkChannelReadResult>.Saved { Value: MarkChannelReadResult.Applied })
        {
            await hub.TryNotifyChannelUpdatedAsync(channel, logger);
            if (receipts.BothOn(req.PeerUserId))
                await TryNotifyReadReceiptAsync(channel);
        }

        await Send.OkAsync(ChannelStateResponse.From(channel, receipts.VisiblePosition(req.PeerUserId)), ct);
    }

    private async Task TryNotifyReadReceiptAsync(UserChannelDocument channel)
    {
        try
        {
            await hub.Clients.User(channel.PeerUserId).ReadReceipt(
                new ReadReceiptNotification(channel.ConversationId, channel.UserId, channel.LastReadMessageId));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push ReadReceipt for conversation {ConversationId}",
                channel.ConversationId);
        }
    }
}
