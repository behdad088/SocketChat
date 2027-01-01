using Chat.Api.Authentication;
using Chat.Storage.Commands;
using Marten;

namespace Chat.Api.Features.Push.SavePushSubscription;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Commands.SavePushSubscription savePushSubscription,
    TimeProvider timeProvider) : Endpoint<Request>
{
    public override void Configure()
    {
        Put("/chat/push/subscriptions");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        await using var session = store.LightweightSession();
        await savePushSubscription(session, new SavePushSubscriptionParameters(
            User.UserId(), req.Endpoint!, req.Keys!.P256dh!, req.Keys.Auth!, timeProvider.GetUtcNow()), ct);
        await session.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
