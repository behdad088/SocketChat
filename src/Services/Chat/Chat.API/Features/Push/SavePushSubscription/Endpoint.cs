using Chat.Api.Authentication;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;

namespace Chat.Api.Features.Push.SavePushSubscription;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Commands.SavePushSubscription savePushSubscription,
    TrimPushSubscriptions trimPushSubscriptions,
    Chat.Storage.Commands.DeletePushSubscription deletePushSubscription,
    TimeProvider timeProvider,
    ILogger<Endpoint> logger) : Endpoint<Request>
{
    public override void Configure()
    {
        Put("/chat/push/subscriptions");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        await using (var session = store.LightweightSession())
        {
            if (await session.LoadAsync<ProfileDocument>(caller, ct) is { IsDeleted: true })
            {
                await Send.ForbiddenAsync(ct);
                return;
            }

            await savePushSubscription(session, new SavePushSubscriptionParameters(
                caller, req.Endpoint!, req.Keys!.P256dh!, req.Keys.Auth!, timeProvider.GetUtcNow()), ct);
            await session.SaveChangesAsync(ct);
        }

        // Checked again after the commit: an account deletion that committed after the first check didn't see this
        // subscription.
        await using (var session = store.LightweightSession())
        {
            if (await session.LoadAsync<ProfileDocument>(caller, ct) is { IsDeleted: true })
            {
                deletePushSubscription(session, new DeletePushSubscriptionParameters(req.Endpoint!, caller));
                await session.SaveChangesAsync(ct);
                await Send.ForbiddenAsync(ct);
                return;
            }
        }

        // Trimmed after the save commits, so saves racing each other all count.
        try
        {
            await using var session = store.LightweightSession();
            await trimPushSubscriptions(session, caller, ct);
            await session.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not trim the push subscriptions of user {UserId}", caller);
        }

        await Send.NoContentAsync(ct);
    }
}
