using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Chat.API.IntegrationTests.Infrastructure;

// Fails only the typing push, as a backplane outage would.
public sealed class ThrowingTypingLifetimeManager(
    ILogger<RedisHubLifetimeManager<ChatHub>> logger,
    IOptions<RedisOptions> options,
    IHubProtocolResolver hubProtocolResolver,
    IOptions<HubOptions> globalHubOptions,
    IOptions<HubOptions<ChatHub>> hubOptions)
    : RedisHubLifetimeManager<ChatHub>(logger, options, hubProtocolResolver, globalHubOptions, hubOptions)
{
    public override Task SendUserAsync(
        string userId, string methodName, object?[] args, CancellationToken cancellationToken = default) =>
        methodName == nameof(IChatClient.TypingChanged)
            ? throw new InvalidOperationException("test")
            : base.SendUserAsync(userId, methodName, args, cancellationToken);
}
