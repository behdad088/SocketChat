using Chat.Api.Authentication;
using Chat.Api.Calls;
using Chat.Api.RateLimiting;
using Microsoft.AspNetCore.Authorization;

namespace Chat.Api.Hubs;

// EndCall, DeclineCall, CallRinging and CallConnected return without an error when they don't apply: two tabs hanging up at once,
// or a tab closing with a fire-and-forget send, must not fail.
public sealed partial class ChatHub
{
    private static readonly StartCallRequestValidator StartCallValidator = new();
    private static readonly CallRequestValidator CallValidator = new();
    private static readonly CallSignalRequestValidator CallSignalValidator = new();
    private static readonly CallConnectedRequestValidator CallConnectedValidator = new();

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task<StartCallResult> StartCall(StartCallRequest request)
    {
        await ValidateAsync(StartCallValidator, request);
        await TakeOrThrowAsync(RateLimitedAction.Call);
        var ct = Context.ConnectionAborted;
        var callerId = CallerId;

        await using var session = store.QuerySession();
        var participants = await FindParticipantsAsync(session, request.ConversationId, ct);
        if (participants is null || !participants.Contains(callerId))
            throw HubErrors.Of(HubErrors.NotFound);

        var calleeId = participants.Single(participant => participant != callerId);
        if (await IsDeletedAsync(session, calleeId, ct))
            throw HubErrors.Of(HubErrors.NotAllowed);

        return await CallStateAsync(() => calls.StartAsync(
                   request.ConversationId, callerId, calleeId, Context.ConnectionId, ct))
               ?? throw HubErrors.Of(HubErrors.Busy);
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task CallRinging(CallRequest request)
    {
        await ValidateAsync(CallValidator, request);
        await CallStateAsync(() => calls.AcknowledgeAsync(request.CallId, CallerId));
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task AcceptCall(CallRequest request)
    {
        await ValidateAsync(CallValidator, request);
        if (!await CallStateAsync(() => calls.AcceptAsync(request.CallId, CallerId, Context.ConnectionId)))
            throw HubErrors.Of(HubErrors.NotFound);
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task DeclineCall(CallRequest request)
    {
        await ValidateAsync(CallValidator, request);
        await CallStateAsync(() => calls.DeclineAsync(request.CallId, CallerId));
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task EndCall(CallRequest request)
    {
        await ValidateAsync(CallValidator, request);
        await CallStateAsync(() => calls.EndAsync(request.CallId, CallerId, Context.ConnectionId));
    }

    // The client sends signals without waiting for a reply, so a signal over the call-signal jar is dropped without an
    // error.
    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task CallSignal(CallSignalRequest request)
    {
        await ValidateAsync(CallSignalValidator, request);
        if (!(await rateLimiter.TakeAsync(CallerId, RateLimitedAction.CallSignal)).IsAllowed)
            return;

        var result = await CallStateAsync(() =>
            calls.SignalAsync(request.CallId, Context.ConnectionId, request.Type, request.Payload));
        switch (result)
        {
            case CallSignalResult.NotFound:
                throw HubErrors.Of(HubErrors.NotFound);
            case CallSignalResult.NotAllowed:
                throw HubErrors.Of(HubErrors.NotAllowed);
        }
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task CallConnected(CallConnectedRequest request)
    {
        await ValidateAsync(CallConnectedValidator, request);
        await CallStateAsync(() => calls.ConnectedAsync(request.CallId, Context.ConnectionId, request.Relayed));
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task RejoinCall(CallRequest request)
    {
        await ValidateAsync(CallValidator, request);
        if (!await CallStateAsync(() => calls.RejoinAsync(request.CallId, CallerId, Context.ConnectionId)))
            throw HubErrors.Of(HubErrors.NotFound);
    }

    private async Task CallStateAsync(Func<Task> action) =>
        await CallStateAsync(async () =>
        {
            await action();
            return true;
        });

    private async Task<T> CallStateAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (CallStateUnavailableException exception)
        {
            logger.LogWarning(exception, "Call state unavailable for user {UserId}", CallerId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }
    }
}
