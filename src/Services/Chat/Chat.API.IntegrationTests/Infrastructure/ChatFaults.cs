using System.Collections.Concurrent;

namespace Chat.API.IntegrationTests.Infrastructure;

// Faults are keyed by conversation, so tests that share the fixture's hosts don't see each other's.
public sealed class ChatFaults
{
    private readonly ConcurrentDictionary<string, byte> _pendingCache = new();
    private readonly ConcurrentDictionary<string, byte> _publish = new();

    public void FailPendingCache(string conversationId) => _pendingCache[conversationId] = 0;

    public bool PendingCacheFails(string conversationId) => _pendingCache.ContainsKey(conversationId);

    public void FailPublish(string conversationId) => _publish[conversationId] = 0;

    public bool PublishFails(string conversationId) => _publish.ContainsKey(conversationId);

    public void Clear(string conversationId)
    {
        _pendingCache.TryRemove(conversationId, out _);
        _publish.TryRemove(conversationId, out _);
    }
}
