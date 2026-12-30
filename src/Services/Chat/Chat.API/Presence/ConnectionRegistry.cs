using System.Collections.Concurrent;

namespace Chat.Api.Presence;

// The connections this instance holds, so heartbeats can keep them alive in Redis.
public sealed class ConnectionRegistry
{
    private readonly ConcurrentDictionary<string, PresenceConnection> _connections = new();

    public void Add(PresenceConnection connection) => _connections[connection.ConnectionId] = connection;

    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

    public IReadOnlyCollection<PresenceConnection> Snapshot() => _connections.Values.ToList();
}
