namespace Chat.Api.Calls;

public static class CallStates
{
    // Stored until both users are locked; never sent to clients.
    public const string Starting = "starting";
    public const string Ringing = "ringing";
    public const string Connecting = "connecting";
    public const string Connected = "connected";
    public const string Ended = "ended";

    // Sent to clients while a bound connection is lost; never stored.
    public const string Reconnecting = "reconnecting";
}

public enum CallSide
{
    Caller,
    Callee
}

public enum CallRejoinResult
{
    NotFound,
    Rebound,
    Unchanged
}

public enum CallDeadlineKind
{
    Ring,
    Push,
    Connect,
    RejoinCaller,
    RejoinCallee,
    Entry
}

// ClaimedUntil is the claim score TakeDueAsync wrote (Unix ms).
public sealed record DueCallDeadline(string CallId, CallDeadlineKind Kind, long ClaimedUntil);

public sealed record CallEnding(
    string Outcome, int? DurationSeconds, string MessageId, DateTimeOffset EndedAt, bool Unannounced = false);

public sealed record CallState(
    string CallId,
    string ConversationId,
    string CallerId,
    string CalleeId,
    string State,
    string CallerConnectionId,
    string? CalleeConnectionId,
    DateTimeOffset StartedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? ConnectedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? CallerLostAt,
    DateTimeOffset? CalleeLostAt,
    CallEnding? Ending)
{
    public CallSide? SideOf(string connectionId) =>
        connectionId == CallerConnectionId ? CallSide.Caller
        : connectionId == CalleeConnectionId ? CallSide.Callee
        : null;

    public string OtherUser(string userId) => userId == CallerId ? CalleeId : CallerId;
}

// The ending applies only while the call is in one of OutcomeByState's states, and then takes that state's outcome.
public sealed record CallEndRule(IReadOnlyDictionary<string, string> OutcomeByState, CallSide? OnlyIfLost = null);
