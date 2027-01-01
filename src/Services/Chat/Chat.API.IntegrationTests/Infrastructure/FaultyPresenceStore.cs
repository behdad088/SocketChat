using Chat.Api.Presence;

namespace Chat.API.IntegrationTests.Infrastructure;

// Heartbeats and sweeps pass through: failing them would expire every test's connections on the host.
public sealed class FaultyPresenceStore(IPresenceStore inner, ChatFaults faults) : IPresenceStore
{
    public Task<bool> ConnectAsync(string userId, string connectionId)
    {
        ThrowIfFailing(userId);
        return inner.ConnectAsync(userId, connectionId);
    }

    public Task DisconnectAsync(string userId, string connectionId)
    {
        ThrowIfFailing(userId);
        return inner.DisconnectAsync(userId, connectionId);
    }

    public Task<IReadOnlyList<string>> RefreshAsync(IReadOnlyCollection<PresenceConnection> connections) =>
        inner.RefreshAsync(connections);

    public Task<IReadOnlySet<string>> OnlineAmongAsync(IReadOnlyCollection<string> userIds)
    {
        foreach (var userId in userIds)
            ThrowIfFailing(userId);
        return inner.OnlineAmongAsync(userIds);
    }

    public Task<IReadOnlyList<PresenceConnection>> ExpireConnectionsAsync(int max) =>
        inner.ExpireConnectionsAsync(max);

    public Task CompleteOfflineAsync(DueOffline due) => inner.CompleteOfflineAsync(due);

    public async Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max)
    {
        var due = await inner.TakeDueOfflineAsync(max);
        foreach (var offline in due)
            await faults.RunAfterTakeDueOfflineAsync(offline.UserId);
        return due;
    }

    private void ThrowIfFailing(string userId)
    {
        if (faults.PresenceFails(userId))
            throw new PresenceUnavailableException(new InvalidOperationException("test"));
    }
}
