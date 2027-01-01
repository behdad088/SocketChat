namespace Chat.Api.Calls;

// Every member throws CallStateUnavailableException when Redis fails.
public interface ICallStore
{
    Task CreateAsync(CallState call);

    Task<CallState?> GetAsync(string callId);

    Task<bool> TryLockUserAsync(string userId, string callId);

    // Leaves a lock that another call holds.
    Task ReleaseUserAsync(string userId, string callId);

    Task<string?> ActiveCallOfAsync(string userId);

    // True only for the first acknowledgement while the call rings.
    Task<bool> TryAcknowledgeAsync(string callId, DateTimeOffset at);

    Task<bool> TryAcceptAsync(string callId, string calleeConnectionId, DateTimeOffset at);

    Task<bool> TryMarkConnectedAsync(string callId, DateTimeOffset at);

    // Null when the call is gone, its state isn't in the rule, or the rule's OnlyIfLost side isn't lost.
    Task<CallEnding?> TryEndAsync(string callId, CallEndRule rule, string messageId, DateTimeOffset at);

    Task<bool> TryMarkLostAsync(string callId, CallSide side, string connectionId, DateTimeOffset at);

    Task<bool> TryRejoinAsync(string callId, CallSide side, string connectionId);

    Task DeleteAsync(string callId);

    Task ScheduleAsync(string callId, CallDeadlineKind kind, DateTimeOffset due);

    Task CancelAsync(string callId, CallDeadlineKind kind);

    // Claims each due deadline for ClaimLease: one caller gets it, and it comes due again unless cancelled.
    Task<IReadOnlyList<DueCallDeadline>> TakeDueAsync(int max);
}
