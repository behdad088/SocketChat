using Chat.Api.Authentication;
using Chat.Storage.Commands;
using Marten;

namespace Chat.Api.Features.Push.DeletePushSubscription;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Commands.DeletePushSubscription deletePushSubscription) : Endpoint<Request>
{
    public override void Configure()
    {
        Delete("/chat/push/subscriptions");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        await using var session = store.LightweightSession();
        deletePushSubscription(session, new DeletePushSubscriptionParameters(req.Endpoint!, User.UserId()));
        await session.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
