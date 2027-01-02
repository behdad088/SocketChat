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

    Task<bool> TryMarkRingingAsync(string callId);

    Task<bool> TryAcceptAsync(string callId, string calleeConnectionId, DateTimeOffset at);

    Task<bool> TryMarkConnectedAsync(string callId, DateTimeOffset at);

    // Null when the call is gone, its state isn't in the rule, or the rule's OnlyIfLost side isn't lost.
    // An announced ending stays unannounced until MarkAnnouncedAsync.
    Task<CallEnding?> TryEndAsync(string callId, CallEndRule rule, string messageId, DateTimeOffset at, bool announce);

    Task MarkAnnouncedAsync(string callId);

    Task<bool> TryMarkLostAsync(string callId, CallSide side, string connectionId, DateTimeOffset at);

    // Unchanged when the side is already bound to this connection and not lost.
    Task<CallRejoinResult> TryRejoinAsync(string callId, CallSide side, string connectionId);

    Task DeleteAsync(string callId);

    Task ScheduleAsync(string callId, CallDeadlineKind kind, DateTimeOffset due);

    Task CancelAsync(string callId, CallDeadlineKind kind);

    // Leaves a deadline that was rescheduled after the claim.
    Task ReleaseClaimAsync(DueCallDeadline due);

    // Claims each due deadline for ClaimLease: one caller gets it, and it comes due again unless cancelled.
    Task<IReadOnlyList<DueCallDeadline>> TakeDueAsync(int max);
}
