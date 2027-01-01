using System.Diagnostics.Metrics;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR.Client;
using static Chat.API.IntegrationTests.Calls.CallClients;

namespace Chat.API.IntegrationTests.Calls;

[Collection(ChatApiCollection.Name)]
public class CallSignalTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Signal_Offer_ReachesOnlyTheBoundCallee()
    {
        await using var chat = await fixture.ChatAsync();
        await using var otherCalleeTab = await fixture.ConnectUserAsync(chat.Recipient);
        await using var otherCallerTab = await fixture.ConnectUserAsync(chat.Sender);
        var bound = Signals(chat.RecipientConnection);
        var others = new[] { Signals(otherCalleeTab), Signals(otherCallerTab), Signals(chat.SenderConnection) };
        var callId = await AcceptedCallAsync(chat);

        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Offer, "test-offer");

        (await bound.WaitForAsync()).ShouldBe(new CallSignalNotification(callId, CallSignalTypes.Offer, "test-offer"));
        await Task.Delay(SilenceWindow);
        others.ShouldAllBe(signals => signals.Items.Count == 0);
    }

    [Fact]
    public async Task Signal_AnswerAndCandidates_ReachTheBoundCaller()
    {
        await using var chat = await fixture.ChatAsync();
        var callerSignals = Signals(chat.SenderConnection);
        var calleeSignals = Signals(chat.RecipientConnection);
        var callId = await AcceptedCallAsync(chat);

        await chat.RecipientConnection.SignalAsync(callId, CallSignalTypes.Answer, "test-answer");
        await chat.RecipientConnection.SignalAsync(callId, CallSignalTypes.Candidate, "test-callee-candidate");
        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Candidate, "test-caller-candidate");

        await callerSignals.WaitForAsync(signal => signal.Payload == "test-answer");
        await callerSignals.WaitForAsync(signal => signal.Payload == "test-callee-candidate");
        await calleeSignals.WaitForAsync(signal => signal.Payload == "test-caller-candidate");
    }

    [Fact]
    public async Task Signal_OfferFromTheCallee_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await AcceptedCallAsync(chat);

        await chat.RecipientConnection.SignalAsync(callId, CallSignalTypes.Offer, "test")
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Signal_AnswerFromTheCaller_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await AcceptedCallAsync(chat);

        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Answer, "test")
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Signal_FromANonBoundTab_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        await using var otherCallerTab = await fixture.ConnectUserAsync(chat.Sender);
        var callId = await AcceptedCallAsync(chat);

        await otherCallerTab.SignalAsync(callId, CallSignalTypes.Offer, "test")
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Signal_WhileRinging_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.SenderConnection.SignalAsync(call.CallId, CallSignalTypes.Offer, "test")
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Signal_AfterTheCallEnded_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await AcceptedCallAsync(chat);
        await chat.SenderConnection.EndAsync(callId);

        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Offer, "test")
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Signal_OverSixteenKilobytes_FailsInvalid()
    {
        await using var chat = await fixture.ChatAsync();
        var calleeSignals = Signals(chat.RecipientConnection);
        var callId = await AcceptedCallAsync(chat);
        var largest = new string('a', CallSignalRequest.MaxPayloadBytes);

        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Offer, largest + "a")
            .ShouldFailWithAsync(HubErrors.Invalid);
        await chat.SenderConnection.SignalAsync(callId, CallSignalTypes.Offer, largest);

        (await calleeSignals.WaitForAsync()).Payload.Length.ShouldBe(CallSignalRequest.MaxPayloadBytes);
    }

    [Fact]
    public async Task Signal_UnknownType_FailsInvalid()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await AcceptedCallAsync(chat);

        await chat.SenderConnection.SignalAsync(callId, "renegotiate", "test")
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Signal_AcrossInstances_ReachesTheBoundPeer()
    {
        await using var secondHost = fixture.CreateHost();
        var caller = await fixture.Seed.ProfileAsync();
        var callee = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, callee);
        await using var callerConnection = await fixture.ConnectUserAsync(caller);
        await using var calleeConnection = await fixture.ConnectUserAsync(callee, secondHost);
        var chat = new HubChat(caller, callee, conversationId, callerConnection, calleeConnection);
        var callerSignals = Signals(callerConnection);
        var calleeSignals = Signals(calleeConnection);
        var accepted = callerConnection.Record<CallAcceptedNotification>(nameof(IChatClient.CallAccepted));

        var callId = await AcceptedCallAsync(chat);
        await accepted.WaitForAsync();
        await callerConnection.SignalAsync(callId, CallSignalTypes.Offer, "test-offer");
        await calleeConnection.SignalAsync(callId, CallSignalTypes.Answer, "test-answer");

        await calleeSignals.WaitForAsync(signal => signal.Payload == "test-offer");
        await callerSignals.WaitForAsync(signal => signal.Payload == "test-answer");
    }

    [Fact]
    public async Task Connected_SendsConnectedToBothUsersOnce()
    {
        var relayedConnections = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "chat.api" && instrument.Name == "chat.calls.connected")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (tags.ToArray().Any(tag => tag.Key == "relayed" && tag.Value is true))
                Interlocked.Add(ref relayedConnections, value);
        });
        listener.Start();
        await using var chat = await fixture.ChatAsync();
        var updates = new[] { chat.SenderConnection, chat.RecipientConnection }
            .Select(connection => connection.Record<CallUpdatedNotification>(nameof(IChatClient.CallUpdated)))
            .ToList();
        var callId = await AcceptedCallAsync(chat);

        await chat.SenderConnection.ConnectedAsync(callId, relayed: true);
        await chat.RecipientConnection.ConnectedAsync(callId, relayed: true);

        foreach (var user in updates)
            await user.WaitForAsync(update => update.State == CallStates.Connected);
        await Task.Delay(SilenceWindow);
        updates.ShouldAllBe(user => user.Items.Count(update => update.State == CallStates.Connected) == 1);
        Interlocked.Read(ref relayedConnections).ShouldBe(1);
    }

    [Fact]
    public async Task Connected_ThenEnd_CountsTheDuration()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var callId = await AcceptedCallAsync(chat);
        await chat.RecipientConnection.ConnectedAsync(callId);

        await Task.Delay(TimeSpan.FromSeconds(1.1));
        await chat.SenderConnection.EndAsync(callId);

        var ending = await ended.WaitForAsync();
        ending.Outcome.ShouldBe(CallOutcomes.Completed);
        ending.DurationSeconds.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(1);
    }

    private static async Task<string> AcceptedCallAsync(HubChat chat)
    {
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);
        return call.CallId;
    }

    private static Recorded<CallSignalNotification> Signals(HubConnection connection) =>
        connection.Record<CallSignalNotification>(nameof(IChatClient.CallSignal));
}
