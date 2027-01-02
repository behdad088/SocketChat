using Chat.Api.Calls;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class FaultyCallStore(ICallStore inner, ChatFaults faults) : ICallStore
{
    public Task CreateAsync(CallState call) => inner.CreateAsync(call);

    public Task<CallState?> GetAsync(string callId) => inner.GetAsync(callId);

    public Task<bool> TryLockUserAsync(string userId, string callId) =>
        faults.LockUserFails(userId) ? throw Unavailable() : inner.TryLockUserAsync(userId, callId);

    public Task ReleaseUserAsync(string userId, string callId) =>
        faults.ReleaseUserFails(userId) ? throw Unavailable() : inner.ReleaseUserAsync(userId, callId);

    public Task<string?> ActiveCallOfAsync(string userId) => inner.ActiveCallOfAsync(userId);

    public Task<bool> TryAcknowledgeAsync(string callId, DateTimeOffset at) => inner.TryAcknowledgeAsync(callId, at);

    public Task<bool> TryMarkRingingAsync(string callId) =>
        faults.TakeMarkRingingRefusal() ? Task.FromResult(false) : inner.TryMarkRingingAsync(callId);

    public Task<bool> TryAcceptAsync(string callId, string calleeConnectionId, DateTimeOffset at) =>
        inner.TryAcceptAsync(callId, calleeConnectionId, at);

    public Task<bool> TryMarkConnectedAsync(string callId, DateTimeOffset at) =>
        inner.TryMarkConnectedAsync(callId, at);

    public Task<CallEnding?> TryEndAsync(
        string callId, CallEndRule rule, string messageId, DateTimeOffset at, bool announce) =>
        inner.TryEndAsync(callId, rule, messageId, at, announce);

    public Task MarkAnnouncedAsync(string callId) => inner.MarkAnnouncedAsync(callId);

    public Task<bool> TryMarkLostAsync(string callId, CallSide side, string connectionId, DateTimeOffset at) =>
        inner.TryMarkLostAsync(callId, side, connectionId, at);

    public Task<CallRejoinResult> TryRejoinAsync(string callId, CallSide side, string connectionId) =>
        inner.TryRejoinAsync(callId, side, connectionId);

    public Task DeleteAsync(string callId) => inner.DeleteAsync(callId);

    public Task ScheduleAsync(string callId, CallDeadlineKind kind, DateTimeOffset due) =>
        faults.TakeScheduleFailure(callId, kind) ? throw Unavailable() : inner.ScheduleAsync(callId, kind, due);

    public Task CancelAsync(string callId, CallDeadlineKind kind) => inner.CancelAsync(callId, kind);

    public Task ReleaseClaimAsync(DueCallDeadline due) => inner.ReleaseClaimAsync(due);

    public Task<IReadOnlyList<DueCallDeadline>> TakeDueAsync(int max) => inner.TakeDueAsync(max);

    private static CallStateUnavailableException Unavailable() => new(new RedisException("test"));
}
