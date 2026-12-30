namespace Chat.Api.Presence;

public record PresenceConnection(string UserId, string ConnectionId);

public record DueOffline(string UserId, DateTimeOffset LastOnline);

public interface IPresenceStore
{
    // True when the user had no live connection and no pending offline check: peers should hear "online".
    Task<bool> ConnectAsync(string userId, string connectionId);

    Task DisconnectAsync(string userId, string connectionId);

    // Returns the users a lost connection brought back online: peers should hear "online".
    Task<IReadOnlyList<string>> RefreshAsync(IReadOnlyCollection<PresenceConnection> connections);

    Task<IReadOnlySet<string>> OnlineAmongAsync(IReadOnlyCollection<string> userIds);

    Task ExpireConnectionsAsync(int max);

    // Each due user is returned by one caller only, and only while it still has no live connection.
    Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max);
}
