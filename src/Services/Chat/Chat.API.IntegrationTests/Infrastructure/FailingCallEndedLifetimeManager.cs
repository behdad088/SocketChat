using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Chat.API.IntegrationTests.Infrastructure;

// Fails only the host's first CallEnded, as a backplane blip would.
public sealed class FailingCallEndedLifetimeManager(
    ILogger<RedisHubLifetimeManager<ChatHub>> logger,
    IOptions<RedisOptions> options,
    IHubProtocolResolver hubProtocolResolver,
    IOptions<HubOptions> globalHubOptions,
    IOptions<HubOptions<ChatHub>> hubOptions)
    : RedisHubLifetimeManager<ChatHub>(logger, options, hubProtocolResolver, globalHubOptions, hubOptions)
{
    private int _failed;

    public override Task SendUsersAsync(
        IReadOnlyList<string> userIds, string methodName, object?[] args, CancellationToken cancellationToken = default) =>
        methodName == nameof(IChatClient.CallEnded) && Interlocked.Exchange(ref _failed, 1) == 0
            ? throw new InvalidOperationException("test")
            : base.SendUsersAsync(userIds, methodName, args, cancellationToken);
}
