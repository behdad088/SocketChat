namespace Chat.Api.Presence;

public record PresenceConnection(string UserId, string ConnectionId);

// Claim is the lease the take wrote; completing passes it back so a newer check for the user is kept.
public record DueOffline(string UserId, DateTimeOffset LastOnline, long Claim);

public interface IPresenceStore
{
    // True when the user had no live connection and no pending offline check: peers should hear "online".
    Task<bool> ConnectAsync(string userId, string connectionId);

    Task DisconnectAsync(string userId, string connectionId);

    // Returns the users a lost connection brought back online: peers should hear "online".
    Task<IReadOnlyList<string>> RefreshAsync(IReadOnlyCollection<PresenceConnection> connections);

    Task<IReadOnlySet<string>> OnlineAmongAsync(IReadOnlyCollection<string> userIds);

    // Returns how many connections it expired.
    Task<int> ExpireConnectionsAsync(int max);

    // Claims each due check for OfflineClaimLease: one caller gets it, and it comes due again unless completed.
    // Users that have a live connection again are not returned.
    Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max);

    Task CompleteOfflineAsync(DueOffline due);
}
