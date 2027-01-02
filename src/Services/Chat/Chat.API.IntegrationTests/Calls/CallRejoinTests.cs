using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Api.Presence;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using static Chat.API.IntegrationTests.Calls.CallClients;

namespace Chat.API.IntegrationTests.Calls;

// The fixture waits 2 s for a lost connection to rejoin.
[Collection(ChatApiCollection.Name)]
public class CallRejoinTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan BeyondTheGrace = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task Disconnect_OfABoundTab_SendsReconnecting()
    {
        await using var chat = await fixture.ChatAsync();
        var updates = Updates(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);

        await chat.RecipientConnection.StopAsync();

        await updates.WaitForAsync(update => update.State == CallStates.Reconnecting);
    }

    [Fact]
    public async Task Rejoin_FromANewConnection_RebindsAndSignalsFlow()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder =>
            builder.UseSetting("Calls:RejoinGrace", "00:00:10"));
        await using var chat = await fixture.ChatAsync(host);
        var updates = Updates(chat.SenderConnection);
        var ended = Ended(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);
        await chat.RecipientConnection.StopAsync();
        await updates.WaitForAsync(update => update.State == CallStates.Reconnecting);

        await using var newConnection = await fixture.ConnectUserAsync(chat.Recipient, host);
        var signals = newConnection.Record<CallSignalNotification>(nameof(IChatClient.CallSignal));
        await newConnection.RejoinAsync(callId);

        await updates.WaitForAsync(update =>
            update.State == CallStates.Connected && updates.Items.Any(seen => seen.State == CallStates.Reconnecting));
        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Candidate, "test-candidate");
        await signals.WaitForAsync(signal => signal.Payload == "test-candidate");
        var deadlines = host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        (await deadlines.SortedSetScoreAsync(CallStore.DeadlinesKey, $"{CallDeadlineKind.RejoinCallee}:{callId}"))
            .ShouldBeNull();
        ended.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Disconnect_WithoutRejoin_AfterConnecting_EndsCompleted()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);

        await chat.RecipientConnection.StopAsync();

        var ending = await ended.WaitForAsync();
        ending.CallId.ShouldBe(callId);
        ending.Outcome.ShouldBe(CallOutcomes.Completed);
        ending.DurationSeconds.ShouldNotBeNull();
    }

    [Fact]
    public async Task Disconnect_OfTheCallerWhileRinging_EndsFailed()
    {
        // Rejoin grace 2 s against a 10 s ring: only the rejoin deadline can end it
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder =>
            builder.UseSetting("Calls:RingTimeout", "00:00:10"));
        await using var chat = await fixture.ChatAsync(host);
        var ended = Ended(chat.RecipientConnection);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.SenderConnection.StopAsync();

        (await ended.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Failed, null));
    }

    [Fact]
    public async Task Rejoin_ThenTheOldConnectionDrops_KeepsTheCall()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var updates = Updates(chat.SenderConnection);
        var ended = Ended(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);
        await secondTab.RejoinAsync(callId);

        await chat.RecipientConnection.StopAsync();

        await Task.Delay(BeyondTheGrace);
        updates.Items.ShouldNotContain(update => update.State == CallStates.Reconnecting);
        ended.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Disconnect_OfAnUnboundTab_KeepsTheRejoinDeadline()
    {
        await using var chat = await fixture.ChatAsync();
        var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var callId = await ConnectedCallAsync(chat);
        var updates = Updates(chat.SenderConnection);
        await chat.RecipientConnection.StopAsync();
        await updates.WaitForAsync(update => update.State == CallStates.Reconnecting);
        var deadlines = fixture.Factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var member = $"{CallDeadlineKind.RejoinCallee}:{callId}";
        var scheduled = await deadlines.SortedSetScoreAsync(CallStore.DeadlinesKey, member);

        await secondTab.DisposeAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        scheduled.ShouldNotBeNull();
        (await deadlines.SortedSetScoreAsync(CallStore.DeadlinesKey, member)).ShouldBe(scheduled);
    }

    [Fact]
    public async Task Rejoin_WhileTheOtherSideIsStillLost_SendsReconnecting()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder =>
            builder.UseSetting("Calls:RejoinGrace", "00:00:10"));
        await using var chat = await fixture.ChatAsync(host);
        var callerUpdates = Updates(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);
        await chat.RecipientConnection.StopAsync();
        await callerUpdates.WaitForAsync(update => update.State == CallStates.Reconnecting);
        await chat.SenderConnection.StopAsync();

        await using var newCaller = await fixture.ConnectUserAsync(chat.Sender, host);
        var updates = Updates(newCaller);
        await newCaller.RejoinAsync(callId);

        (await updates.WaitForAsync()).State.ShouldBe(CallStates.Reconnecting);
    }

    [Fact]
    public async Task Rejoin_ByTheHealthySideWhileTheOtherIsLost_SendsNothing()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder =>
            builder.UseSetting("Calls:RejoinGrace", "00:00:10"));
        await using var chat = await fixture.ChatAsync(host);
        var updates = Updates(chat.SenderConnection);
        var callId = await ConnectedCallAsync(chat);
        await chat.RecipientConnection.StopAsync();
        await updates.WaitForAsync(update => update.State == CallStates.Reconnecting);
        var seen = updates.Items.Count;

        await chat.SenderConnection.RejoinAsync(callId);

        await Task.Delay(SilenceWindow);
        updates.Items.Count.ShouldBe(seen);
    }

    [Fact]
    public async Task Rejoin_ByANonParticipant_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        await using var outsider = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var callId = await ConnectedCallAsync(chat);

        await outsider.RejoinAsync(callId).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Rejoin_ByTheCalleeWhileRinging_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.RejoinAsync(call.CallId).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Rejoin_AfterTheCallEnded_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await ConnectedCallAsync(chat);
        await chat.SenderConnection.EndAsync(callId);

        await chat.SenderConnection.RejoinAsync(callId).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task PresenceSweep_ExpiredConnection_CountsAsLost()
    {
        await using var chat = await fixture.ChatAsync();
        var updates = Updates(chat.SenderConnection);
        await ConnectedCallAsync(chat);

        fixture.Factory.Services.GetRequiredService<ConnectionRegistry>().Remove(chat.RecipientConnection.ConnectionId!);

        await updates.WaitForAsync(update => update.State == CallStates.Reconnecting);
    }

    [Fact]
    public async Task Connect_WhileACallRings_RingsTheNewTab()
    {
        await using var chat = await fixture.ChatAsync();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await using var newTab = ChatApiFixture.BuildConnection(fixture.Factory, TestTokens.Create(chat.Recipient));
        var incoming = newTab.Record<IncomingCallNotification>(nameof(IChatClient.IncomingCall));
        await newTab.StartAsync();

        (await incoming.WaitForAsync()).ShouldBe(
            new IncomingCallNotification(call.CallId, chat.ConversationId, chat.Sender));
    }

    private static Recorded<CallUpdatedNotification> Updates(HubConnection connection) =>
        connection.Record<CallUpdatedNotification>(nameof(IChatClient.CallUpdated));

    private static Recorded<CallEndedNotification> Ended(HubConnection connection) =>
        connection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
}
