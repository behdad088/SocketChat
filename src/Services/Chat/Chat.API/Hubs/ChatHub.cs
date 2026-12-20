using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed class ChatHub : Hub<IChatClient>
{
    public const string Path = "/hubs/chat";
    public const string RedisChannelPrefix = "socketchat.chat";
}
