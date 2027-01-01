using Chat.API.IntegrationTests.Calls;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Hubs;

// Every test starts a chat between new users, so each sender starts with full jars.
[Collection(ChatApiCollection.Name)]
public class HubRateLimitTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Chat.Api.Program> _host = null!;

    public Task InitializeAsync()
    {
        _host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("RateLimits:SendBurst:Capacity", "3")
            .UseSetting("RateLimits:SendBurst:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:Edit:Capacity", "2")
            .UseSetting("RateLimits:Edit:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:Typing:Capacity", "2")
            .UseSetting("RateLimits:Typing:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:Call:Capacity", "1")
            .UseSetting("RateLimits:Call:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:CallSignal:Capacity", "1")
            .UseSetting("RateLimits:CallSignal:RefillEvery", "01:00:00"));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Send_OverTheBurst_FailsWithRateLimited()
    {
        await using var chat = await fixture.ChatAsync(_host);
        for (var i = 0; i < 3; i++)
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.RateLimited);
    }

    [Fact]
    public async Task Send_RefusedForTheRateLimit_ReservesNothing()
    {
        await using var chat = await fixture.ChatAsync(_host);
        for (var i = 0; i < 3; i++)
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        var refused = Request(chat.ConversationId);

        await SendAsync(chat.SenderConnection, refused).ShouldFailWithAsync(HubErrors.RateLimited);

        var cache = _host.Services.GetRequiredService<IPendingMessageCache>();
        (await cache.FindCorrelationAsync(chat.Sender, refused.CorrelationId)).ShouldBeNull();
    }

    [Fact]
    public async Task Send_ResendOfAReservedCorrelationId_IsNotCharged()
    {
        await using var chat = await fixture.ChatAsync(_host);
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        var third = Request(chat.ConversationId);
        var sent = await SendAsync(chat.SenderConnection, third);

        var resent = await SendAsync(chat.SenderConnection, third);

        resent.MessageId.ShouldBe(sent.MessageId);
    }

    [Fact]
    public async Task StartCall_OverTheJar_FailsRateLimited()
    {
        await using var chat = await fixture.ChatAsync(_host);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.SenderConnection.EndAsync(call.CallId);

        await chat.SenderConnection.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.RateLimited);
    }

    [Fact]
    public async Task Signal_OverTheJar_IsDroppedSilently()
    {
        await using var chat = await fixture.ChatAsync(_host);
        var signals = chat.RecipientConnection.Record<CallSignalNotification>(nameof(IChatClient.CallSignal));
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);

        // Capacity 1 with no refill: the second signal finds the jar empty.
        await chat.SenderConnection.SignalAsync(call.CallId, CallSignalTypes.Offer, "test-first");
        await chat.SenderConnection.SignalAsync(call.CallId, CallSignalTypes.Candidate, "test-second");

        await signals.WaitForAsync(signal => signal.Payload == "test-first");
        await Task.Delay(CallClients.SilenceWindow);
        signals.Items.ShouldNotContain(signal => signal.Payload == "test-second");
    }

    [Fact]
    public async Task Typing_OverTheJar_IsDroppedSilently()
    {
        await using var chat = await fixture.ChatAsync(_host);
        var received = 0;
        chat.RecipientConnection.On<TypingNotification>(
            nameof(IChatClient.TypingChanged), _ => Interlocked.Increment(ref received));

        // Capacity 2 with no refill: the third signal finds the jar empty.
        for (var i = 0; i < 3; i++)
            await chat.SenderConnection.InvokeAsync(
                nameof(ChatHub.Typing), new TypingRequest(chat.ConversationId, true));

        await Task.Delay(TimeSpan.FromSeconds(1));
        received.ShouldBe(2);
    }

    [Fact]
    public async Task Reactions_And_Edits_ShareOneJar()
    {
        await using var chat = await fixture.ChatAsync(_host);
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await chat.SenderConnection.InvokeAsync(
            nameof(ChatHub.SetReaction), new SetReactionRequest(chat.ConversationId, messageId, "👍"));
        await chat.SenderConnection.InvokeAsync(
            nameof(ChatHub.RemoveReaction), new RemoveReactionRequest(chat.ConversationId, messageId));

        await chat.SenderConnection.InvokeAsync(
                nameof(ChatHub.EditMessage), new EditMessageRequest(chat.ConversationId, messageId, "test 2"))
            .ShouldFailWithAsync(HubErrors.RateLimited);
    }

    private static SendMessageRequest Request(string conversationId) =>
        new(conversationId, "test", null, Guid.NewGuid().ToString("N"));

    private static Task<SendMessageResult> SendAsync(HubConnection connection, SendMessageRequest request) =>
        connection.InvokeAsync<SendMessageResult>(nameof(ChatHub.SendMessage), request);
}
