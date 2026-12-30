using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record ListPushSubscriptionsParameters(string UserId);

public delegate Task<IReadOnlyList<PushSubscriptionDocument>> ListPushSubscriptions(
    IQuerySession session,
    ListPushSubscriptionsParameters parameters,
    CancellationToken ct);

public class ListPushSubscriptionsQuery
{
    public async Task<IReadOnlyList<PushSubscriptionDocument>> Execute(
        IQuerySession session,
        ListPushSubscriptionsParameters parameters,
        CancellationToken ct) =>
        await session.Query<PushSubscriptionDocument>()
            .Where(subscription => subscription.UserId == parameters.UserId)
            .ToListAsync(ct);
}
