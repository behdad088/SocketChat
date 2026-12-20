using System.Net;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Hubs;

[Collection(ChatApiCollection.Name)]
public class ChatHubTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Connect_WithoutAToken_Returns401()
    {
        var exception = await Should.ThrowAsync<HttpRequestException>(fixture.ConnectAsync(fixture.Factory, null));

        exception.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Connect_WithoutTheReadPermission_Returns403()
    {
        var token = TestTokens.Create(NewUserId(), permissions: [ChatPermissions.Write]);

        var exception = await Should.ThrowAsync<HttpRequestException>(fixture.ConnectAsync(fixture.Factory, token));

        exception.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Connect_WithATokenInTheQueryString_Connects()
    {
        await using var connection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(NewUserId()));

        connection.State.ShouldBe(HubConnectionState.Connected);
    }

    [Fact]
    public async Task UserMessage_SentFromAnotherHost_ReachesTheUser()
    {
        var recipient = NewUserId();
        var bystander = NewUserId();
        await using var hostB = fixture.CreateHost();
        await using var recipientConnection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(recipient));
        await using var bystanderConnection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(bystander));
        var recipientReceived = Receive(recipientConnection);
        var bystanderReceived = Receive(bystanderConnection);
        await WaitForUserSubscribersAsync(recipient, hosts: 1);
        await WaitForUserSubscribersAsync(bystander, hosts: 1);

        await hostB.Services.GetRequiredService<IHubContext<ChatHub>>().Clients.User(recipient).SendAsync("Test", "test");

        (await recipientReceived.WaitAsync(ReceiveTimeout)).ShouldBe("test");
        await Task.Delay(SilenceWindow);
        bystanderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task UserMessage_ReachesEveryConnectionOfTheUserOnEveryHost()
    {
        var userId = NewUserId();
        await using var hostB = fixture.CreateHost();
        await using var connectionOnA = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(userId));
        await using var connectionOnB = await fixture.ConnectAsync(hostB, TestTokens.Create(userId));
        var receivedOnA = Receive(connectionOnA);
        var receivedOnB = Receive(connectionOnB);
        await WaitForUserSubscribersAsync(userId, hosts: 2);

        await fixture.Factory.Services.GetRequiredService<IHubContext<ChatHub>>().Clients.User(userId)
            .SendAsync("Test", "test");

        (await receivedOnA.WaitAsync(ReceiveTimeout)).ShouldBe("test");
        (await receivedOnB.WaitAsync(ReceiveTimeout)).ShouldBe("test");
    }

    [Fact]
    public async Task Backplane_ChannelsUseTheSocketChatPrefix()
    {
        var userId = NewUserId();
        await using var connection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(userId));
        await WaitForUserSubscribersAsync(userId, hosts: 1);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);

        var channels = ((RedisResult[])Server(redis).Execute("PUBSUB", "CHANNELS", "*")!)
            .Select(channel => (string)channel!)
            .Where(channel => channel.Contains(nameof(ChatHub)))
            .ToList();

        channels.ShouldNotBeEmpty();
        channels.ShouldAllBe(channel => channel.StartsWith(ChatHub.RedisChannelPrefix));
    }

    private static string NewUserId() => $"test-user-{Guid.NewGuid()}";

    private static Task<string> Receive(HubConnection connection)
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<string>("Test", message => received.TrySetResult(message));
        return received.Task;
    }

    private static IServer Server(IConnectionMultiplexer redis) => redis.GetServer(redis.GetEndPoints()[0]);

    // The handshake completes before SignalR subscribes the user's channel, so a message sent as
    // soon as StartAsync returns can be published to no subscriber. Each host subscribes once per user.
    private async Task WaitForUserSubscribersAsync(string userId, int hosts)
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var server = Server(redis);
        var deadline = DateTime.UtcNow + ReceiveTimeout;
        while (true)
        {
            var channels = (RedisResult[])server.Execute("PUBSUB", "CHANNELS", $"*:user:{userId}")!;
            if (channels.Length == 1)
            {
                var subscribers = (RedisResult[])server.Execute("PUBSUB", "NUMSUB", (string)channels[0]!)!;
                if ((long)subscribers[1] >= hosts)
                    return;
            }

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"{hosts} host(s) did not subscribe the channel of {userId}.");
            await Task.Delay(50);
        }
    }
}
