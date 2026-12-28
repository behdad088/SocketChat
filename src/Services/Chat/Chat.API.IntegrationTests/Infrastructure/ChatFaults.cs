using System.Collections.Concurrent;

namespace Chat.API.IntegrationTests.Infrastructure;

// Faults are keyed by conversation, so tests that share the fixture's hosts don't see each other's.
public sealed class ChatFaults
{
    private readonly ConcurrentDictionary<string, byte> _pendingCache = new();

    public void FailPendingCache(string conversationId) => _pendingCache[conversationId] = 0;

    public bool PendingCacheFails(string conversationId) => _pendingCache.ContainsKey(conversationId);
}
