using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.FindFirst("sub")?.Value;
}
