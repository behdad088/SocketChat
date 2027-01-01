using System.Diagnostics.Metrics;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR.Client;
using static Chat.API.IntegrationTests.Calls.CallClients;

namespace Chat.API.IntegrationTests.Calls;

[Collection(ChatApiCollection.Name)]
public class CallTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task StartCall_RingsEveryCalleeTab()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var first = chat.RecipientConnection.Record<IncomingCallNotification>(nameof(IChatClient.IncomingCall));
        var second = secondTab.Record<IncomingCallNotification>(nameof(IChatClient.IncomingCall));

        var result = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        var expected = new IncomingCallNotification(result.CallId, chat.ConversationId, chat.Sender);
        (await first.WaitForAsync()).ShouldBe(expected);
        (await second.WaitForAsync()).ShouldBe(expected);
        result.CalleeReachable.ShouldBeTrue();
    }

    [Fact]
    public async Task CallRinging_FirstAcknowledgement_SendsRingingToBothUsers()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var seen = new[] { chat.SenderConnection, chat.RecipientConnection, secondTab }
            .Select(connection => connection.Record<CallUpdatedNotification>(nameof(IChatClient.CallUpdated)))
            .ToList();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.RingingAsync(call.CallId);
        await secondTab.RingingAsync(call.CallId);

        foreach (var updates in seen)
            (await updates.WaitForAsync()).ShouldBe(new CallUpdatedNotification(call.CallId, CallStates.Ringing));
        await Task.Delay(SilenceWindow);
        seen.ShouldAllBe(updates => updates.Items.Count == 1);
    }

    [Fact]
    public async Task AcceptCall_FirstTabWins()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var accepted = chat.SenderConnection.Record<CallAcceptedNotification>(nameof(IChatClient.CallAccepted));
        var updates = new[] { chat.SenderConnection, chat.RecipientConnection, secondTab }
            .Select(connection => connection.Record<CallUpdatedNotification>(nameof(IChatClient.CallUpdated)))
            .ToList();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.AcceptAsync(call.CallId);
        await secondTab.AcceptAsync(call.CallId).ShouldFailWithAsync(HubErrors.NotFound);

        (await accepted.WaitForAsync()).ShouldBe(new CallAcceptedNotification(call.CallId));
        foreach (var tab in updates)
            await tab.WaitForAsync(update => update.State == CallStates.Connecting);
    }

    [Fact]
    public async Task AcceptCall_ByTheCaller_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.SenderConnection.AcceptAsync(call.CallId).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task EndCall_AfterAccept_EndsCompletedAndWritesOneEntry()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondTab = await fixture.ConnectUserAsync(chat.Recipient);
        var ended = new[] { chat.SenderConnection, chat.RecipientConnection, secondTab }
            .Select(connection => connection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded)))
            .ToList();
        var callerEntries = chat.SenderConnection.RecordEntries();
        var calleeEntries = chat.RecipientConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);

        await chat.SenderConnection.EndAsync(call.CallId);

        foreach (var tab in ended)
            (await tab.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Completed, 0));
        foreach (var entries in new[] { callerEntries, calleeEntries })
        {
            var entry = await entries.WaitForEntryAsync(call.CallId);
            entry.SenderId.ShouldBe(chat.Sender);
            entry.Content.ShouldBe("");
            entry.Call.ShouldBe(new CallNotification(call.CallId, CallOutcomes.Completed, 0));
        }

        await Task.Delay(SilenceWindow);
        callerEntries.Items.Count(message => message.Kind == "call").ShouldBe(1);
    }

    [Fact]
    public async Task EndCall_ByTheCallerWhileRinging_EndsMissed()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = chat.RecipientConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var entries = chat.RecipientConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.SenderConnection.EndAsync(call.CallId);

        (await ended.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Missed, null));
        (await entries.WaitForEntryAsync(call.CallId)).Call!.Outcome.ShouldBe(CallOutcomes.Missed);
    }

    [Fact]
    public async Task EndCall_ByTheCalleeAfterAccept_EndsCompleted()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);

        await chat.RecipientConnection.EndAsync(call.CallId);

        (await ended.WaitForAsync()).Outcome.ShouldBe(CallOutcomes.Completed);
    }

    [Fact]
    public async Task DeclineCall_EndsDeclined()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var entries = chat.SenderConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.DeclineAsync(call.CallId);

        (await ended.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Declined, null));
        (await entries.WaitForEntryAsync(call.CallId)).Call!.Outcome.ShouldBe(CallOutcomes.Declined);
    }

    [Fact]
    public async Task EndCall_FromANonBoundTab_ChangesNothing()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondCallerTab = await fixture.ConnectUserAsync(chat.Sender);
        var ended = chat.RecipientConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await secondCallerTab.EndAsync(call.CallId);
        await chat.RecipientConnection.EndAsync(call.CallId);

        await Task.Delay(SilenceWindow);
        ended.Items.ShouldBeEmpty();
        await chat.RecipientConnection.AcceptAsync(call.CallId);
    }

    [Fact]
    public async Task StartCall_WhenTheCalleeIsInACall_FailsBusyAndWritesABusyEntry()
    {
        await using var chat = await fixture.ChatAsync();
        await using var other = await CalleeOnAnotherCallAsync(chat.Recipient);
        var callerEntries = chat.SenderConnection.RecordEntries();
        var calleeEntries = chat.RecipientConnection.RecordEntries();
        var incoming = chat.RecipientConnection.Record<IncomingCallNotification>(nameof(IChatClient.IncomingCall));

        await chat.SenderConnection.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.Busy);

        foreach (var entries in new[] { callerEntries, calleeEntries })
        {
            var entry = await entries.WaitForAsync(message =>
                message.Kind == "call" && message.ConversationId == chat.ConversationId);
            entry.SenderId.ShouldBe(chat.Sender);
            entry.Call!.Outcome.ShouldBe(CallOutcomes.Busy);
        }

        await Task.Delay(SilenceWindow);
        incoming.Items.ShouldNotContain(notification => notification.ConversationId == chat.ConversationId);
    }

    [Fact]
    public async Task StartCall_WhileTheCallerIsInACall_FailsBusyWithoutAnEntry()
    {
        await using var chat = await fixture.ChatAsync();
        await using var secondCallerTab = await fixture.ConnectUserAsync(chat.Sender);
        var entries = chat.SenderConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await secondCallerTab.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.Busy);

        await Task.Delay(SilenceWindow);
        entries.Items.ShouldBeEmpty();
        await chat.RecipientConnection.AcceptAsync(call.CallId);
    }

    [Fact]
    public async Task StartCall_AfterAnEndedCall_Succeeds()
    {
        await using var chat = await fixture.ChatAsync();
        var first = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.DeclineAsync(first.CallId);

        var second = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        second.CallId.ShouldNotBe(first.CallId);
    }

    [Fact]
    public async Task StartCall_NotAParticipant_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        await using var outsider = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());

        await outsider.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task StartCall_UnknownConversation_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();

        await chat.SenderConnection.StartCallAsync(Ulid.NewUlid().ToString()).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task StartCall_ToADeletedAccount_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        await fixture.Seed.DeleteProfileAsync(chat.Recipient);

        await chat.SenderConnection.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task StartCall_InvalidConversationId_FailsInvalid()
    {
        await using var chat = await fixture.ChatAsync();

        await chat.SenderConnection.StartCallAsync("not-a-ulid").ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Calls_CountStartedAndEnded()
    {
        var started = 0L;
        var declined = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "chat.api" && instrument.Name.StartsWith("chat.calls."))
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument.Name == "chat.calls.started")
                Interlocked.Add(ref started, value);
            if (instrument.Name == "chat.calls.ended" && tags.ToArray()
                    .Any(tag => tag.Key == "outcome" && (string?)tag.Value == CallOutcomes.Declined))
                Interlocked.Add(ref declined, value);
        });
        listener.Start();
        await using var chat = await fixture.ChatAsync();
        var ended = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));

        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.DeclineAsync(call.CallId);
        await ended.WaitForAsync();

        Interlocked.Read(ref started).ShouldBeGreaterThanOrEqualTo(1);
        Interlocked.Read(ref declined).ShouldBeGreaterThanOrEqualTo(1);
    }

    private async Task<HubChat> CalleeOnAnotherCallAsync(string callee)
    {
        var third = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(third, callee);
        var thirdConnection = await fixture.ConnectUserAsync(third);
        var calleeConnection = await fixture.ConnectUserAsync(callee);
        await thirdConnection.StartCallAsync(conversationId);
        return new HubChat(third, callee, conversationId, thirdConnection, calleeConnection);
    }
}
