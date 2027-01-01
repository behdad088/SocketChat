using Chat.Api.Calls;
using Chat.Api.Presence;
using Chat.Api.RateLimiting;
using Chat.Api.Redis;
using Chat.Messaging;
using FluentValidation;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub(
    IDocumentStore store,
    IPendingMessageCache pendingCache,
    IConversationMembershipCache membershipCache,
    IChatEventPublisher publisher,
    TimeProvider timeProvider,
    Chat.Storage.Commands.EditMessage editMessage,
    Chat.Storage.Commands.DeleteMessage deleteMessage,
    Chat.Storage.Commands.SetReaction setReaction,
    Chat.Storage.Commands.RemoveReaction removeReaction,
    IPresenceStore presenceStore,
    ConnectionRegistry registry,
    PresenceAnnouncer presenceAnnouncer,
    IRateLimiter rateLimiter,
    CallReferee calls,
    ILogger<ChatHub> logger) : Hub<IChatClient>
{
    public const string Path = "/hubs/chat";
    public const string RedisChannelPrefix = "socketchat.chat:";

    // SignalR creates a hub per invocation, so this covers one call: a hanging database costs it one timeout, not one
    // per check.
    private bool _databaseDown;

    private string CallerId => Context.UserIdentifier!;

    private async Task TakeOrThrowAsync(RateLimitedAction action)
    {
        if (!(await rateLimiter.TakeAsync(CallerId, action)).IsAllowed)
            throw HubErrors.Of(HubErrors.RateLimited);
    }

    private static async Task ValidateAsync<T>(IValidator<T> validator, T? request)
    {
        if (request is null || !(await validator.ValidateAsync(request)).IsValid)
            throw HubErrors.Of(HubErrors.Invalid);
    }
}
