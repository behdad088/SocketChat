using Chat.Api.Redis;
using Chat.Messaging;
using FluentValidation;
using Marten;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub(
    IDocumentStore store,
    IPendingMessageCache pendingCache,
    IChatEventPublisher publisher,
    TimeProvider timeProvider,
    Chat.Storage.Commands.EditMessage editMessage,
    Chat.Storage.Commands.DeleteMessage deleteMessage,
    Chat.Storage.Commands.SetReaction setReaction,
    Chat.Storage.Commands.RemoveReaction removeReaction,
    ILogger<ChatHub> logger) : Hub<IChatClient>
{
    public const string Path = "/hubs/chat";
    public const string RedisChannelPrefix = "socketchat.chat";

    private string CallerId => Context.UserIdentifier!;

    private static async Task ValidateAsync<T>(IValidator<T> validator, T? request)
    {
        if (request is null || !(await validator.ValidateAsync(request)).IsValid)
            throw HubErrors.Of(HubErrors.Invalid);
    }
}
