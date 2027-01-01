using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public delegate Task TrimPushSubscriptions(IDocumentSession session, string userId, CancellationToken ct);

public class TrimPushSubscriptionsCommand
{
    public async Task Execute(IDocumentSession session, string userId, CancellationToken ct)
    {
        var evicted = await session.Query<PushSubscriptionDocument>()
            .Where(subscription => subscription.UserId == userId)
            .OrderByDescending(subscription => subscription.CreatedAt)
            .ThenBy(subscription => subscription.Id)
            .Skip(PushSubscriptionDocument.MaxPerUser)
            .Select(subscription => new { subscription.Id, subscription.CreatedAt })
            .ToListAsync(ct);
        foreach (var subscription in evicted)
        {
            // A save between this read and the commit moves CreatedAt on, and the row stays.
            session.DeleteWhere<PushSubscriptionDocument>(stored =>
                stored.Id == subscription.Id && stored.UserId == userId && stored.CreatedAt == subscription.CreatedAt);
        }
    }
}
