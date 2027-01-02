using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using static Chat.API.IntegrationTests.Calls.CallClients;

namespace Chat.API.IntegrationTests.Calls;

[Collection(ChatApiCollection.Name)]
public class CallFaultTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task AcceptCall_WhenTheConnectDeadlineCannotBeScheduled_KeepsRingingUntilTheRingDeadline()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        fixture.Faults.FailScheduleOnce(call.CallId, CallDeadlineKind.Connect);

        (await Should.ThrowAsync<HubException>(() => chat.RecipientConnection.AcceptAsync(call.CallId)))
            .Message.ShouldContain(HubErrors.Unavailable);

        (await ended.WaitForAsync()).Outcome.ShouldBe(CallOutcomes.Missed);
    }

    [Fact]
    public async Task Disconnect_WhenTheRejoinDeadlineCannotBeScheduled_LeavesTheCallUnmarked()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await ConnectedCallAsync(chat);
        fixture.Faults.FailScheduleOnce(callId, CallDeadlineKind.RejoinCallee);

        await chat.RecipientConnection.StopAsync();
        await Task.Delay(SilenceWindow);

        var store = fixture.Factory.Services.GetRequiredService<ICallStore>();
        (await store.GetAsync(callId)).ShouldNotBeNull().CalleeLostAt.ShouldBeNull();
    }

    [Fact]
    public async Task EndCall_WhenReleasingTheUsersFails_LetsThemCallAgain()
    {
        await using var chat = await fixture.ChatAsync();
        var callId = await ConnectedCallAsync(chat);
        var callerEnded = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var calleeEnded = chat.RecipientConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        fixture.Faults.FailReleaseUser(chat.Sender);
        fixture.Faults.FailReleaseUser(chat.Recipient);
        try
        {
            await chat.SenderConnection.EndAsync(callId);
            await callerEnded.WaitForAsync();
            await calleeEnded.WaitForAsync();

            var next = await chat.RecipientConnection.StartCallAsync(chat.ConversationId);

            next.CallId.ShouldNotBe(callId);
        }
        finally
        {
            fixture.Faults.RestoreReleaseUser(chat.Sender);
            fixture.Faults.RestoreReleaseUser(chat.Recipient);
        }
    }

    [Fact]
    public async Task StartCall_WhenTheRingWasLostBeforeRinging_FailsUnavailableAndLeavesTheUsersFree()
    {
        await using var chat = await fixture.ChatAsync();
        fixture.Faults.RefuseMarkRingingOnce();

        await chat.SenderConnection.StartCallAsync(chat.ConversationId).ShouldFailWithAsync(HubErrors.Unavailable);

        (await chat.SenderConnection.StartCallAsync(chat.ConversationId)).CallId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task StartCall_WhenLockingTheCalleeFails_LeavesNoTraceAfterTheRingDeadline()
    {
        await using var chat = await fixture.ChatAsync();
        var callerEnded = chat.SenderConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var calleeEnded = chat.RecipientConnection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
        var entries = chat.SenderConnection.RecordEntries();
        fixture.Faults.FailLockUser(chat.Recipient);
        try
        {
            await Should.ThrowAsync<HubException>(() => chat.SenderConnection.StartCallAsync(chat.ConversationId));
        }
        finally
        {
            fixture.Faults.RestoreLockUser(chat.Recipient);
        }

        // Ring deadline 3 s, plus the sweeps and the entry publish a missed call would have had
        await Task.Delay(TimeSpan.FromSeconds(5));

        callerEnded.Items.ShouldBeEmpty();
        calleeEnded.Items.ShouldBeEmpty();
        entries.Items.ShouldNotContain(message => message.Kind == "call");
        var store = fixture.Factory.Services.GetRequiredService<ICallStore>();
        (await store.ActiveCallOfAsync(chat.Sender)).ShouldBeNull();
    }
}
