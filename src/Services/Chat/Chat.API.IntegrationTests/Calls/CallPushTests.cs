using System.Diagnostics;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Push;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Calls;

// The fixture's callee tab has 0.5 s to acknowledge before the push.
[Collection(ChatApiCollection.Name)]
public class CallPushTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan NoPushWindow = TimeSpan.FromSeconds(1.5);

    [Fact]
    public async Task StartCall_ToAnOfflineCallee_PushesAtOnce()
    {
        var (caller, callee, conversationId) = await PeopleAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);
        var clock = Stopwatch.StartNew();

        var call = await callerConnection.StartCallAsync(conversationId);

        var push = await fixture.Push.WaitForAsync(endpoint);
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
        call.CalleeReachable.ShouldBeTrue();
        using var payload = JsonDocument.Parse(push.Payload);
        payload.RootElement.GetProperty("type").GetString().ShouldBe("call");
        payload.RootElement.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        payload.RootElement.GetProperty("call_id").GetString().ShouldBe(call.CallId);
        payload.RootElement.GetProperty("sender_id").GetString().ShouldBe(caller);
        payload.RootElement.GetProperty("sender_name").GetString().ShouldBe("Test Caller");
        payload.RootElement.GetProperty("preview").GetString().ShouldBe("📞 Incoming voice call");
        push.Options.ShouldBe(new PushMessageOptions(TimeSpan.FromSeconds(45), "high", conversationId));
    }

    [Fact]
    public async Task StartCall_ToAnOfflineCalleeWithoutSubscriptions_IsNotReachable()
    {
        var (caller, _, conversationId) = await PeopleAsync();
        await using var callerConnection = await fixture.ConnectUserAsync(caller);

        var call = await callerConnection.StartCallAsync(conversationId);

        call.CalleeReachable.ShouldBeFalse();
    }

    [Fact]
    public async Task StartCall_ToAnOfflineCalleeWithAMutedChat_IsNotReachable()
    {
        var (caller, callee, conversationId) = await PeopleAsync();
        await fixture.Seed.SetPreferencesAsync(callee, caller, ChannelState.Muted, isPinned: null);
        await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);

        var call = await callerConnection.StartCallAsync(conversationId);

        call.CalleeReachable.ShouldBeFalse();
    }

    [Fact]
    public async Task StartCall_ToAnOfflineCalleeWhenWebPushIsOff_IsNotReachable()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder =>
            builder.UseSetting("WebPush:PublicKey", ""));
        var (caller, callee, conversationId) = await PeopleAsync();
        await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller, host);

        var call = await callerConnection.StartCallAsync(conversationId);

        call.CalleeReachable.ShouldBeFalse();
    }

    [Fact]
    public async Task StartCall_CalleeTabNeverAcknowledges_PushesAfterTheDelay()
    {
        var (caller, callee, conversationId) = await PeopleAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);
        await using var calleeConnection = await fixture.ConnectUserAsync(callee);

        var call = await callerConnection.StartCallAsync(conversationId);

        using var payload = JsonDocument.Parse((await fixture.Push.WaitForAsync(endpoint)).Payload);
        payload.RootElement.GetProperty("call_id").GetString().ShouldBe(call.CallId);
    }

    [Fact]
    public async Task StartCall_CalleeTabAcknowledges_SendsNoPush()
    {
        var (caller, callee, conversationId) = await PeopleAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);
        await using var calleeConnection = await fixture.ConnectUserAsync(callee);

        var call = await callerConnection.StartCallAsync(conversationId);
        await calleeConnection.RingingAsync(call.CallId);

        await Task.Delay(NoPushWindow);
        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    [Fact]
    public async Task StartCall_MutedChat_SendsNoPush()
    {
        var (caller, callee, conversationId) = await PeopleAsync();
        await fixture.Seed.SetPreferencesAsync(callee, caller, ChannelState.Muted, isPinned: null);
        var endpoint = await fixture.Seed.PushSubscriptionAsync(callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);

        await callerConnection.StartCallAsync(conversationId);

        await Task.Delay(NoPushWindow);
        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    private async Task<(string Caller, string Callee, string ConversationId)> PeopleAsync()
    {
        var caller = await fixture.Seed.ProfileAsync("Test", "Caller");
        var callee = await fixture.Seed.ProfileAsync();
        return (caller, callee, await fixture.Seed.ConversationAsync(caller, callee));
    }
}
