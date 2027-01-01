using Chat.Api.Authentication;
using Chat.Api.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private static readonly TypingRequestValidator TypingValidator = new();

    // Clients send this without waiting for a reply: a refused, unknown or unreadable call returns without an error.
    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task Typing(TypingRequest request)
    {
        await ValidateAsync(TypingValidator, request);
        var callerId = CallerId;
        if (!(await rateLimiter.TakeAsync(callerId, RateLimitedAction.Typing)).IsAllowed)
            return;

        await using var session = store.QuerySession();
        IReadOnlyList<string>? participants;
        try
        {
            participants = await FindParticipantsAsync(session, request.ConversationId, Context.ConnectionAborted);
        }
        catch (HubException)
        {
            return;
        }

        if (participants is null || !participants.Contains(callerId))
            return;

        var peer = participants.Single(participant => participant != callerId);
        try
        {
            await Clients.User(peer)
                .TypingChanged(new TypingNotification(request.ConversationId, callerId, request.IsTyping));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push TypingChanged to user {UserId}", peer);
        }
    }
}
