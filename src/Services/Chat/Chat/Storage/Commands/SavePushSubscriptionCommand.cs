using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record SavePushSubscriptionParameters(
    string UserId, string Endpoint, string P256dh, string Auth, DateTimeOffset CreatedAt);

public delegate Task SavePushSubscription(
    IDocumentSession session, SavePushSubscriptionParameters parameters, CancellationToken ct);

public class SavePushSubscriptionCommand
{
    // An endpoint saved by another user moves to this one: the browser was signed into another account.
    public async Task Execute(IDocumentSession session, SavePushSubscriptionParameters parameters, CancellationToken ct)
    {
        var id = PushSubscriptionDocument.CreateId(parameters.Endpoint);
        session.Store(new PushSubscriptionDocument
        {
            Id = id,
            UserId = parameters.UserId,
            Endpoint = parameters.Endpoint,
            P256dh = parameters.P256dh,
            Auth = parameters.Auth,
            CreatedAt = parameters.CreatedAt
        });

        // The subscription being saved is the newest, so it takes one of the places.
        var evicted = await session.Query<PushSubscriptionDocument>()
            .Where(subscription => subscription.UserId == parameters.UserId && subscription.Id != id)
            .OrderByDescending(subscription => subscription.CreatedAt)
            .Skip(PushSubscriptionDocument.MaxPerUser - 1)
            .Select(subscription => subscription.Id)
            .ToListAsync(ct);
        foreach (var evictedId in evicted)
            session.DeleteWhere<PushSubscriptionDocument>(
                subscription => subscription.Id == evictedId && subscription.UserId == parameters.UserId);
    }
}
