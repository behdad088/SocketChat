using Chat.Api.Hubs;
using Chat.Api.Presence;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Chat.Api.Calls;

public enum CallSignalResult
{
    Relayed,
    NotFound,
    NotAllowed
}

// Decides every step of a call from the state in ICallStore; hub methods and the sweeper only report what happened.
public sealed class CallReferee(
    ICallStore store,
    IPresenceStore presenceStore,
    IHubContext<ChatHub, IChatClient> hub,
    CallEntryPublisher entryPublisher,
    CallMetrics metrics,
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IOptions<CallOptions> options,
    ILogger<CallReferee> logger) : IConnectionLossListener
{
    private static readonly CallEndRule CallerHangsUp = Rule(
        (CallStates.Ringing, CallOutcomes.Missed),
        (CallStates.Connecting, CallOutcomes.Completed),
        (CallStates.Connected, CallOutcomes.Completed));

    private static readonly CallEndRule CalleeHangsUp = Rule(
        (CallStates.Connecting, CallOutcomes.Completed),
        (CallStates.Connected, CallOutcomes.Completed));

    private static readonly CallEndRule CalleeDeclines = Rule((CallStates.Ringing, CallOutcomes.Declined));

    private static readonly CallEndRule CalleeBusy = Rule((CallStates.Starting, CallOutcomes.Busy));

    private static readonly CallEndRule RingTimesOut = Rule((CallStates.Ringing, CallOutcomes.Missed));

    private static readonly CallEndRule ConnectTimesOut = Rule((CallStates.Connecting, CallOutcomes.Failed));

    private static readonly CallEndRule RejoinTimesOut = Rule(
        (CallStates.Ringing, CallOutcomes.Failed),
        (CallStates.Connecting, CallOutcomes.Failed),
        (CallStates.Connected, CallOutcomes.Completed));

    private CallOptions Options => options.Value;

    public async Task<StartCallResult?> StartAsync(
        string conversationId, string callerId, string calleeId, string connectionId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var call = new CallState(
            Ulid.NewUlid(now).ToString(), conversationId, callerId, calleeId, CallStates.Starting, connectionId, null,
            now, null, null, null, null, null, null);

        await store.CreateAsync(call);
        await store.ScheduleAsync(call.CallId, CallDeadlineKind.Ring, now + Options.RingTimeout);
        if (!await store.TryLockUserAsync(callerId, call.CallId))
        {
            await store.DeleteAsync(call.CallId);
            await store.CancelAsync(call.CallId, CallDeadlineKind.Ring);
            return null;
        }

        metrics.Started();
        logger.LogInformation("Call {CallId} started in {ConversationId}", call.CallId, conversationId);
        if (!await store.TryLockUserAsync(calleeId, call.CallId))
        {
            await TryEndAsync(call, CalleeBusy, announce: false);
            return null;
        }

        if (!await store.TryMarkRingingAsync(call.CallId))
        {
            await ReleaseUsersAsync(call);
            await store.CancelAsync(call.CallId, CallDeadlineKind.Ring);
            throw new CallStateUnavailableException(
                new InvalidOperationException($"Call {call.CallId} lost its ring deadline before it rang."));
        }

        var online = await IsOnlineAsync(calleeId);
        await store.ScheduleAsync(call.CallId, CallDeadlineKind.Push, online ? now + Options.PushDelay : now);
        await SendAsync(
            () => hub.Clients.User(calleeId).IncomingCall(
                new IncomingCallNotification(call.CallId, conversationId, callerId)),
            "IncomingCall", call.CallId);
        return new StartCallResult(call.CallId, online || await CanNotifyAsync(calleeId, callerId, ct));
    }

    public async Task AcknowledgeAsync(string callId, string userId)
    {
        var call = await store.GetAsync(callId);
        if (call is null || call.CalleeId != userId || call.State != CallStates.Ringing)
            return;

        if (await store.TryAcknowledgeAsync(callId, timeProvider.GetUtcNow()))
            await SendUpdatedAsync(call, CallStates.Ringing);
    }

    public async Task<bool> AcceptAsync(string callId, string userId, string connectionId)
    {
        var call = await store.GetAsync(callId);
        var now = timeProvider.GetUtcNow();
        if (call is null || call.CalleeId != userId || call.State != CallStates.Ringing)
            return false;

        await store.ScheduleAsync(callId, CallDeadlineKind.Connect, now + Options.ConnectTimeout);
        if (!await store.TryAcceptAsync(callId, connectionId, now))
            return false;

        logger.LogInformation("Call {CallId} accepted", callId);
        await store.CancelAsync(callId, CallDeadlineKind.Ring);
        await store.CancelAsync(callId, CallDeadlineKind.Push);
        await SendAsync(
            () => hub.Clients.Client(call.CallerConnectionId).CallAccepted(new CallAcceptedNotification(callId)),
            "CallAccepted", callId);
        await SendUpdatedAsync(call, CallStates.Connecting);
        return true;
    }

    public async Task DeclineAsync(string callId, string userId)
    {
        var call = await store.GetAsync(callId);
        if (call is not null && call.CalleeId == userId)
            await TryEndAsync(call, CalleeDeclines, announce: true);
    }

    public async Task EndAsync(string callId, string userId, string connectionId)
    {
        var call = await store.GetAsync(callId);
        if (call is null)
            return;

        var rule = call.SideOf(connectionId) switch
        {
            CallSide.Caller when call.CallerId == userId => CallerHangsUp,
            CallSide.Callee when call.CalleeId == userId => CalleeHangsUp,
            _ => null
        };
        if (rule is not null)
            await TryEndAsync(call, rule, announce: true);
    }

    public async Task<CallSignalResult> SignalAsync(string callId, string connectionId, string type, string payload)
    {
        var call = await store.GetAsync(callId);
        var side = call?.SideOf(connectionId);
        if (call is null || side is null || call.State is not (CallStates.Connecting or CallStates.Connected))
            return CallSignalResult.NotFound;
        if ((type == CallSignalTypes.Offer && side != CallSide.Caller) ||
            (type == CallSignalTypes.Answer && side != CallSide.Callee))
            return CallSignalResult.NotAllowed;

        var target = side == CallSide.Caller ? call.CalleeConnectionId! : call.CallerConnectionId;
        await SendAsync(
            () => hub.Clients.Client(target).CallSignal(new CallSignalNotification(callId, type, payload)),
            "CallSignal", callId);
        return CallSignalResult.Relayed;
    }

    public async Task ConnectedAsync(string callId, string connectionId, bool relayed)
    {
        var call = await store.GetAsync(callId);
        if (call?.SideOf(connectionId) is null || !await store.TryMarkConnectedAsync(callId, timeProvider.GetUtcNow()))
            return;

        metrics.Connected(relayed);
        logger.LogInformation("Call {CallId} connected, relayed: {Relayed}", callId, relayed);
        await store.CancelAsync(callId, CallDeadlineKind.Connect);
        await SendUpdatedAsync(call, CallStates.Connected);
    }

    // The call goes on: audio flows peer to peer and may be fine. Only the connection that is bound to a side counts.
    public async Task ConnectionLostAsync(PresenceConnection connection, CancellationToken ct)
    {
        var callId = await store.ActiveCallOfAsync(connection.UserId);
        var call = callId is null ? null : await store.GetAsync(callId);
        var side = call?.SideOf(connection.ConnectionId);
        var now = timeProvider.GetUtcNow();
        if (call is null || side is null || call.State == CallStates.Ended)
            return;

        await store.ScheduleAsync(call.CallId, RejoinKind(side.Value), now + Options.RejoinGrace);
        if (!await store.TryMarkLostAsync(call.CallId, side.Value, connection.ConnectionId, now))
            return;

        logger.LogInformation("Call {CallId} lost its {Side} connection", call.CallId, side);
        await SendUpdatedAsync(call, CallStates.Reconnecting);
    }

    public async Task<bool> RejoinAsync(string callId, string userId, string connectionId)
    {
        var call = await store.GetAsync(callId);
        CallSide? side = call is null ? null
            : userId == call.CallerId ? CallSide.Caller
            : userId == call.CalleeId ? CallSide.Callee
            : null;
        if (call is null || side is null)
            return false;

        // A bound tab rejoins whenever it hears reconnecting, so answering a rejoin that changed nothing would loop.
        var result = await store.TryRejoinAsync(callId, side.Value, connectionId);
        if (result != CallRejoinResult.Rebound)
            return result == CallRejoinResult.Unchanged;

        logger.LogInformation("Call {CallId} rejoined by the {Side}", callId, side);
        await store.CancelAsync(callId, RejoinKind(side.Value));
        var rejoined = await store.GetAsync(callId) ?? call;
        var otherLost = side == CallSide.Caller ? rejoined.CalleeLostAt : rejoined.CallerLostAt;
        await SendUpdatedAsync(call, otherLost is null ? rejoined.State : CallStates.Reconnecting);
        return true;
    }

    // A tab that opens while the user's call rings, such as one opened from the push notification, rings too.
    public async Task RingAgainAsync(string userId, string connectionId)
    {
        var callId = await store.ActiveCallOfAsync(userId);
        var call = callId is null ? null : await store.GetAsync(callId);
        if (call is null || call.CalleeId != userId || call.State != CallStates.Ringing)
            return;

        await SendAsync(
            () => hub.Clients.Client(connectionId).IncomingCall(
                new IncomingCallNotification(call.CallId, call.ConversationId, call.CallerId)),
            "IncomingCall", call.CallId);
    }

    // A handled wake-up is released only while it still holds this claim, so a deadline rescheduled meanwhile under the
    // same member survives. An entry wake-up whose publish fails stays claimed and comes due again after the lease.
    public async Task HandleDueAsync(DueCallDeadline due, CancellationToken ct)
    {
        var call = await store.GetAsync(due.CallId);
        switch (due.Kind)
        {
            case CallDeadlineKind.Entry when call?.Ending is { } ending:
                await ReleaseUsersAsync(call);
                if (ending.Unannounced && !await AnnounceAsync(call, ending))
                    return;
                await PublishEntryAsync(call, ending);
                return;
            case CallDeadlineKind.Ring when call?.State == CallStates.Starting:
                await ReleaseUsersAsync(call);
                await store.DeleteAsync(call.CallId);
                break;
            case CallDeadlineKind.Ring when call?.State == CallStates.Ringing:
                await TryEndAsync(call, RingTimesOut, announce: true);
                break;
            case CallDeadlineKind.Push when call is { State: CallStates.Ringing, AcknowledgedAt: null }:
                await NotifyIncomingAsync(call, ct);
                break;
            case CallDeadlineKind.Connect when call?.State == CallStates.Connecting:
                await TryEndAsync(call, ConnectTimesOut, announce: true);
                break;
            case CallDeadlineKind.RejoinCaller when call?.CallerLostAt is not null:
                await TryEndAsync(call, RejoinTimesOut with { OnlyIfLost = CallSide.Caller }, announce: true);
                break;
            case CallDeadlineKind.RejoinCallee when call?.CalleeLostAt is not null:
                await TryEndAsync(call, RejoinTimesOut with { OnlyIfLost = CallSide.Callee }, announce: true);
                break;
        }

        await store.ReleaseClaimAsync(due);
    }

    // The ending order in the relay ADR: the entry deadline first, so a crash after the state change still publishes.
    private async Task TryEndAsync(CallState call, CallEndRule rule, bool announce)
    {
        if (!rule.OutcomeByState.ContainsKey(call.State))
            return;

        var now = timeProvider.GetUtcNow();
        await store.ScheduleAsync(call.CallId, CallDeadlineKind.Entry, now + Options.EntryFirstRetry);
        var ending = await store.TryEndAsync(call.CallId, rule, Ulid.NewUlid(now).ToString(), now, announce);
        if (ending is null)
            return;

        metrics.Ended(ending.Outcome);
        logger.LogInformation(
            "Call {CallId} ended {Outcome} after {DurationSeconds} s",
            call.CallId, ending.Outcome, ending.DurationSeconds);
        await ReleaseUsersAsync(call);
        // A CallEnded that couldn't be sent leaves the entry to the entry wake-up, which sends it first.
        if (announce && !await AnnounceAsync(call, ending))
            return;
        await PublishEntryAsync(call, ending);
    }

    private async Task<bool> AnnounceAsync(CallState call, CallEnding ending)
    {
        if (!await SendAsync(
                () => hub.Clients.Users([call.CallerId, call.CalleeId]).CallEnded(
                    new CallEndedNotification(call.CallId, ending.Outcome, ending.DurationSeconds)),
                "CallEnded", call.CallId))
            return false;

        try
        {
            await store.MarkAnnouncedAsync(call.CallId);
        }
        catch (CallStateUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not mark call {CallId} announced", call.CallId);
        }

        return true;
    }

    private async Task ReleaseUsersAsync(CallState call)
    {
        try
        {
            await store.ReleaseUserAsync(call.CallerId, call.CallId);
            await store.ReleaseUserAsync(call.CalleeId, call.CallId);
        }
        catch (CallStateUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not release the users of call {CallId}", call.CallId);
        }
    }

    private async Task<bool> PublishEntryAsync(CallState call, CallEnding ending)
    {
        try
        {
            await entryPublisher.PublishAsync(
                new CallEntry(
                    ending.MessageId, call.ConversationId, call.CallerId, call.CalleeId, call.CallId,
                    ending.Outcome, ending.DurationSeconds, ending.EndedAt),
                CancellationToken.None);
        }
        // The publish runs without a caller token, so a cancellation here is ChatEventPublisher's timeout: a broker
        // outage, which the entry wake-up retries.
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not publish the entry of call {CallId}; it will be retried", call.CallId);
            return false;
        }

        try
        {
            await store.DeleteAsync(call.CallId);
            await store.CancelAsync(call.CallId, CallDeadlineKind.Entry);
        }
        catch (CallStateUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not clear call {CallId} after publishing its entry", call.CallId);
        }

        return true;
    }

    private Task SendUpdatedAsync(CallState call, string state) =>
        SendAsync(
            () => hub.Clients.Users([call.CallerId, call.CalleeId]).CallUpdated(
                new CallUpdatedNotification(call.CallId, state)),
            "CallUpdated", call.CallId);

    private async Task<bool> SendAsync(Func<Task> send, string @event, string callId)
    {
        try
        {
            await send();
            return true;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not send {Event} for call {CallId}", @event, callId);
            return false;
        }
    }

    // CallNotifier is scoped, so each push gets its WebPushSender, and so its HttpClient, from IHttpClientFactory.
    private async Task NotifyIncomingAsync(CallState call, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CallNotifier>().NotifyIncomingAsync(call, ct);
    }

    private async Task<bool> CanNotifyAsync(string calleeId, string callerId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<CallNotifier>()
                .CanNotifyAsync(calleeId, callerId, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not read the push subscriptions of callee {UserId}", calleeId);
            return false;
        }
    }

    // When presence can't be read the callee counts as offline, so the push goes out at once.
    private async Task<bool> IsOnlineAsync(string userId)
    {
        try
        {
            return (await presenceStore.OnlineAmongAsync([userId])).Contains(userId);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read presence of callee {UserId}", userId);
            return false;
        }
    }

    private static CallDeadlineKind RejoinKind(CallSide side) =>
        side == CallSide.Caller ? CallDeadlineKind.RejoinCaller : CallDeadlineKind.RejoinCallee;

    private static CallEndRule Rule(params (string State, string Outcome)[] outcomes) =>
        new(outcomes.ToDictionary(pair => pair.State, pair => pair.Outcome));
}
