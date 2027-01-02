using System.Collections.Concurrent;
using Chat.Api.Calls;

namespace Chat.API.IntegrationTests.Infrastructure;

// Faults are keyed by conversation, so tests that share the fixture's hosts don't see each other's. The database
// fault is the exception: it fails every host's commands, which the collection's tests running one at a time allows.
public sealed class ChatFaults
{
    private int _databaseDown;
    private readonly ConcurrentQueue<string> _refusedCommands = new();
    private readonly ConcurrentDictionary<string, byte> _pendingCache = new();
    private readonly ConcurrentDictionary<string, byte> _publish = new();
    private readonly ConcurrentDictionary<string, byte> _publishTimeout = new();
    private readonly ConcurrentDictionary<string, byte> _afterAdd = new();
    private readonly ConcurrentDictionary<string, byte> _correlationLookup = new();
    private readonly ConcurrentDictionary<string, byte> _presence = new();
    private readonly ConcurrentDictionary<string, bool> _peerLookup = new();
    private readonly ConcurrentDictionary<string, byte> _lastOnline = new();
    private readonly ConcurrentDictionary<(string CallId, CallDeadlineKind Kind), byte> _schedule = new();
    private readonly ConcurrentDictionary<string, byte> _lockUser = new();
    private readonly ConcurrentDictionary<string, byte> _releaseUser = new();
    private int _markRingingRefusals;
    private readonly ConcurrentDictionary<string, Func<Task>> _afterTakeDueOffline = new();
    private readonly ConcurrentDictionary<string, Func<Task>> _beforeIsPending = new();
    private readonly ConcurrentDictionary<string, Func<Task>> _afterCorrelationLookup = new();
    private readonly ConcurrentDictionary<string, Func<Task>> _afterPendingList = new();
    private readonly ConcurrentDictionary<string, Func<Task>> _beforeMessageChanges = new();
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task>> _beforePublish = new();
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task>> _afterMessageCommit = new();

    public IDisposable FailDatabase()
    {
        _refusedCommands.Clear();
        Interlocked.Increment(ref _databaseDown);
        return new Restore(() => Interlocked.Decrement(ref _databaseDown));
    }

    public bool DatabaseFails => Volatile.Read(ref _databaseDown) > 0;

    // The SQL of every command the database fault refused, from every host.
    public IReadOnlyCollection<string> RefusedCommands => _refusedCommands.ToArray();

    public void RecordRefusedCommand(string sql) => _refusedCommands.Enqueue(sql);

    public void ClearRefusedCommands() => _refusedCommands.Clear();

    public void FailPendingCache(string conversationId) => _pendingCache[conversationId] = 0;

    public bool PendingCacheFails(string conversationId) => _pendingCache.ContainsKey(conversationId);

    public void FailPublish(string conversationId) => _publish[conversationId] = 0;

    public bool PublishFails(string conversationId) => _publish.ContainsKey(conversationId);

    // ChatEventPublisher cancels a publish the broker doesn't confirm in time, so an outage surfaces as cancellation.
    public void TimeOutPublish(string conversationId) => _publishTimeout[conversationId] = 0;

    public bool PublishTimesOut(string conversationId) => _publishTimeout.ContainsKey(conversationId);

    // Keyed by correlation id: the reservation lookup knows no conversation.
    public void FailCorrelationLookup(string correlationId) => _correlationLookup[correlationId] = 0;

    public bool CorrelationLookupFails(string correlationId) => _correlationLookup.ContainsKey(correlationId);

    // Keyed by user id: presence knows no conversation.
    public void FailPresence(string userId) => _presence[userId] = 0;

    public bool PresenceFails(string userId) => _presence.ContainsKey(userId);

    public void RestorePresence(string userId) => _presence.TryRemove(userId, out _);

    public void FailPeerLookupOnce(string userId) => _peerLookup[userId] = false;

    // True the first time for a user set to fail; the lookup then throws once.
    public bool TakePeerLookupFailure(string userId) => _peerLookup.TryUpdate(userId, true, false);

    public bool PeerLookupFailed(string userId) => _peerLookup.TryGetValue(userId, out var failed) && failed;

    public void FailLastOnline(string userId) => _lastOnline[userId] = 0;

    public bool LastOnlineFails(string userId) => _lastOnline.ContainsKey(userId);

    // Runs once, right after a sweep takes the user's offline check and finds no live connection.
    public void AfterTakeDueOffline(string userId, Func<Task> action) => _afterTakeDueOffline[userId] = action;

    public Task RunAfterTakeDueOfflineAsync(string userId) =>
        _afterTakeDueOffline.TryRemove(userId, out var action) ? action() : Task.CompletedTask;

    // The add reaches Redis, then the call fails as a timed-out reply would.
    public void FailAfterAdd(string conversationId) => _afterAdd[conversationId] = 0;

    public bool AddFailsAfterApplying(string conversationId) => _afterAdd.ContainsKey(conversationId);

    // Runs once, right before the pending cache is asked whether a message of the conversation is pending.
    public void BeforeIsPending(string conversationId, Func<Task> action) => _beforeIsPending[conversationId] = action;

    public Task RunBeforeIsPendingAsync(string conversationId) =>
        _beforeIsPending.TryRemove(conversationId, out var action) ? action() : Task.CompletedTask;

    // Runs once, right after the hub looks up a reservation for the correlation id.
    public void AfterCorrelationLookup(string correlationId, Func<Task> action) =>
        _afterCorrelationLookup[correlationId] = action;

    public Task RunAfterCorrelationLookupAsync(string correlationId) =>
        _afterCorrelationLookup.TryRemove(correlationId, out var action) ? action() : Task.CompletedTask;

    // Runs once, right after the pending cache has been listed for the conversation.
    public void AfterPendingList(string conversationId, Func<Task> action) => _afterPendingList[conversationId] = action;

    public Task RunAfterPendingListAsync(string conversationId) =>
        _afterPendingList.TryRemove(conversationId, out var action) ? action() : Task.CompletedTask;

    // Runs once, right before the database is asked for the conversation's message changes.
    public void BeforeMessageChanges(string conversationId, Func<Task> action) =>
        _beforeMessageChanges[conversationId] = action;

    public Task RunBeforeMessageChangesAsync(string conversationId) =>
        _beforeMessageChanges.TryRemove(conversationId, out var action) ? action() : Task.CompletedTask;

    // Runs once, right before the conversation's MessageCreated is published, with the publish's token.
    public void BeforePublish(string conversationId, Func<CancellationToken, Task> action) =>
        _beforePublish[conversationId] = action;

    public Task RunBeforePublishAsync(string conversationId, CancellationToken ct) =>
        _beforePublish.TryRemove(conversationId, out var action) ? action(ct) : Task.CompletedTask;

    // Runs once, right after a session that writes the message commits, with the token SaveChangesAsync got.
    public void AfterMessageCommit(string messageId, Func<CancellationToken, Task> action) =>
        _afterMessageCommit[messageId] = action;

    public Task RunAfterMessageCommitAsync(string messageId, CancellationToken ct) =>
        _afterMessageCommit.TryRemove(messageId, out var action) ? action(ct) : Task.CompletedTask;

    // Keyed by call id: the call store knows no conversation.
    public void FailScheduleOnce(string callId, CallDeadlineKind kind) => _schedule[(callId, kind)] = 0;

    public bool TakeScheduleFailure(string callId, CallDeadlineKind kind) => _schedule.TryRemove((callId, kind), out _);

    public void FailLockUser(string userId) => _lockUser[userId] = 0;

    public void RestoreLockUser(string userId) => _lockUser.TryRemove(userId, out _);

    public bool LockUserFails(string userId) => _lockUser.ContainsKey(userId);

    public void FailReleaseUser(string userId) => _releaseUser[userId] = 0;

    public void RestoreReleaseUser(string userId) => _releaseUser.TryRemove(userId, out _);

    public bool ReleaseUserFails(string userId) => _releaseUser.ContainsKey(userId);

    public void RefuseMarkRingingOnce() => Interlocked.Exchange(ref _markRingingRefusals, 1);

    public bool TakeMarkRingingRefusal() => Interlocked.Exchange(ref _markRingingRefusals, 0) == 1;

    public void Clear(string conversationId)
    {
        _pendingCache.TryRemove(conversationId, out _);
        _publish.TryRemove(conversationId, out _);
        _publishTimeout.TryRemove(conversationId, out _);
        _afterAdd.TryRemove(conversationId, out _);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
