using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using static Chat.API.IntegrationTests.Calls.CallClients;

namespace Chat.API.IntegrationTests.Calls;

// The fixture rings for 3 s and waits 2 s for a connection.
[Collection(ChatApiCollection.Name)]
public class CallDeadlineTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan RingTimeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task RingDeadline_EndsMissedWithAnEntry()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var entries = chat.RecipientConnection.RecordEntries();

        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        (await ended.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Missed, null));
        (await entries.WaitForEntryAsync(call.CallId)).Call!.Outcome.ShouldBe(CallOutcomes.Missed);
    }

    [Fact]
    public async Task ConnectDeadline_EndsFailed()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.RecipientConnection);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.AcceptAsync(call.CallId);

        (await ended.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Failed, null));
    }

    [Fact]
    public async Task Deadlines_AfterConnected_DoNothing()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);

        await chat.RecipientConnection.ConnectedAsync(call.CallId);

        await Task.Delay(RingTimeout + SilenceWindow);
        ended.Items.ShouldBeEmpty();
        await chat.SenderConnection.EndAsync(call.CallId);
    }

    [Fact]
    public async Task EntryDeadline_ForALiveCall_IsReleased()
    {
        await using var chat = await fixture.ChatAsync();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);
        var store = fixture.Factory.Services.GetRequiredService<ICallStore>();
        await store.ScheduleAsync(call.CallId, CallDeadlineKind.Entry, DateTimeOffset.UtcNow);

        await Task.Delay(TimeSpan.FromSeconds(1));

        var deadlines = fixture.Factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        (await deadlines.SortedSetScoreAsync(CallStore.DeadlinesKey, $"{CallDeadlineKind.Entry}:{call.CallId}"))
            .ShouldBeNull();
        (await store.GetAsync(call.CallId)).ShouldNotBeNull().State.ShouldBe(CallStates.Connecting);
    }

    [Fact]
    public async Task EndCall_AtTheRingDeadline_EndsOnce()
    {
        var chats = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => fixture.ChatAsync()));
        try
        {
            var ended = chats.Select(chat => Ended(chat.SenderConnection)).ToList();
            var callerEntries = chats.Select(chat => chat.SenderConnection.RecordEntries()).ToList();
            var calleeEntries = chats.Select(chat => chat.RecipientConnection.RecordEntries()).ToList();
            var calls = await Task.WhenAll(chats.Select(chat => chat.SenderConnection.StartCallAsync(chat.ConversationId)));

            var referee = fixture.Factory.Services.GetRequiredService<CallReferee>();
            await Task.WhenAll(chats.Select((chat, i) => Task.WhenAll(
                referee.HandleDueAsync(
                    new DueCallDeadline(calls[i].CallId, CallDeadlineKind.Ring, 0), CancellationToken.None),
                referee.EndAsync(calls[i].CallId, chat.Sender, chat.SenderConnection.ConnectionId!))));

            for (var i = 0; i < chats.Length; i++)
            {
                await ended[i].WaitForAsync();
                await callerEntries[i].WaitForEntryAsync(calls[i].CallId);
                await calleeEntries[i].WaitForEntryAsync(calls[i].CallId);
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
            for (var i = 0; i < chats.Length; i++)
            {
                ended[i].Items.ShouldHaveSingleItem().Outcome.ShouldBe(CallOutcomes.Missed);
                callerEntries[i].Items.Count(message => message.Call?.CallId == calls[i].CallId).ShouldBe(1);
                calleeEntries[i].Items.Count(message => message.Call?.CallId == calls[i].CallId).ShouldBe(1);
            }
        }
        finally
        {
            foreach (var chat in chats)
                await chat.DisposeAsync();
        }
    }

    [Fact]
    public async Task Ending_WhenThePublishFails_RetriesWithTheSameMessageIdAndFreesBothUsers()
    {
        await using var chat = await fixture.ChatAsync();
        var entries = chat.SenderConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        fixture.Faults.FailPublish(chat.ConversationId);
        try
        {
            await chat.RecipientConnection.DeclineAsync(call.CallId);

            var store = fixture.Factory.Services.GetRequiredService<ICallStore>();
            var ending = (await store.GetAsync(call.CallId)).ShouldNotBeNull().Ending.ShouldNotBeNull();
            await CallSomeoneNewAsync(chat.Sender, chat.SenderConnection);
            await CallSomeoneNewAsync(chat.Recipient, chat.RecipientConnection);
            await Task.Delay(SilenceWindow);
            entries.Items.Count(message => message.Call?.CallId == call.CallId).ShouldBe(0);

            fixture.Faults.Clear(chat.ConversationId);

            var entry = await entries.WaitForEntryAsync(call.CallId);
            entry.Id.ShouldBe(ending.MessageId);
            entry.Call!.Outcome.ShouldBe(CallOutcomes.Declined);
            await Task.Delay(TimeSpan.FromSeconds(2));
            entries.Items.Count(message => message.Call?.CallId == call.CallId).ShouldBe(1);
            (await store.GetAsync(call.CallId)).ShouldBeNull();
        }
        finally
        {
            fixture.Faults.Clear(chat.ConversationId);
        }
    }

    [Fact]
    public async Task Ending_WhenCallEndedCannotBeSent_ResendsItOnceAndPublishesTheEntry()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<HubLifetimeManager<ChatHub>, FailingCallEndedLifetimeManager>()));
        await using var chat = await fixture.ChatAsync(host);
        var ended = Ended(chat.SenderConnection);
        var entries = chat.SenderConnection.RecordEntries();
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);

        await chat.RecipientConnection.DeclineAsync(call.CallId);

        (await ended.WaitForAsync()).Outcome.ShouldBe(CallOutcomes.Declined);
        await entries.WaitForEntryAsync(call.CallId);
        // Beyond another claim lease (2 s)
        await Task.Delay(TimeSpan.FromSeconds(3));
        ended.Items.ShouldHaveSingleItem();
        entries.Items.Count(message => message.Call?.CallId == call.CallId).ShouldBe(1);
    }

    [Fact]
    public async Task Ending_WhenThePublishFails_SendsCallEndedOnce()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        fixture.Faults.FailPublish(chat.ConversationId);
        try
        {
            await chat.RecipientConnection.DeclineAsync(call.CallId);

            await ended.WaitForAsync();
            // Entry retries at 2 s and every 2 s lease after it
            await Task.Delay(TimeSpan.FromSeconds(5));
            ended.Items.ShouldHaveSingleItem();
        }
        finally
        {
            fixture.Faults.Clear(chat.ConversationId);
        }
    }

    [Fact]
    public async Task Ending_WhenThePublishTimesOut_StillEndsTheCall()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        fixture.Faults.TimeOutPublish(chat.ConversationId);
        try
        {
            await chat.RecipientConnection.DeclineAsync(call.CallId);

            (await ended.WaitForAsync()).Outcome.ShouldBe(CallOutcomes.Declined);
        }
        finally
        {
            fixture.Faults.Clear(chat.ConversationId);
        }
    }

    [Fact]
    public async Task Sweeper_WhenAnEntryPublishTimesOut_KeepsRunning()
    {
        await using var timingOut = await fixture.ChatAsync();
        await using var next = await fixture.ChatAsync();
        var firstEnded = Ended(timingOut.SenderConnection);
        var nextEnded = Ended(next.SenderConnection);
        fixture.Faults.TimeOutPublish(timingOut.ConversationId);
        try
        {
            await timingOut.SenderConnection.StartCallAsync(timingOut.ConversationId);
            await firstEnded.WaitForAsync();

            var call = await next.SenderConnection.StartCallAsync(next.ConversationId);

            (await nextEnded.WaitForAsync()).ShouldBe(new CallEndedNotification(call.CallId, CallOutcomes.Missed, null));
        }
        finally
        {
            fixture.Faults.Clear(timingOut.ConversationId);
        }
    }

    [Fact]
    public async Task RingDeadline_WhileAnotherEntryPublishHangs_EndsOnTime()
    {
        await using var hanging = await fixture.ChatAsync();
        await using var onTime = await fixture.ChatAsync();
        var onTimeEnded = Ended(onTime.SenderConnection);
        fixture.Faults.BeforePublish(hanging.ConversationId, _ => Task.Delay(TimeSpan.FromSeconds(5)));

        await hanging.SenderConnection.StartCallAsync(hanging.ConversationId);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await onTime.SenderConnection.StartCallAsync(onTime.ConversationId);

        await onTimeEnded.WaitForAsync();
        clock.Elapsed.ShouldBeLessThan(RingTimeout + TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task EntryWakeUp_WhileItsPublishIsStillRunning_IsNotHandledAgain()
    {
        await using var chat = await fixture.ChatAsync();
        var ended = Ended(chat.SenderConnection);
        var publishes = 0;
        async Task HangAsync(CancellationToken _)
        {
            Interlocked.Increment(ref publishes);
            fixture.Faults.BeforePublish(chat.ConversationId, HangAsync);
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
        fixture.Faults.BeforePublish(chat.ConversationId, HangAsync);

        await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await ended.WaitForAsync();
        await Task.Delay(TimeSpan.FromSeconds(6));

        Volatile.Read(ref publishes).ShouldBe(2);
    }

    private async Task CallSomeoneNewAsync(string userId, HubConnection connection)
    {
        var someone = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(userId, someone);
        var call = await connection.StartCallAsync(conversationId);
        await connection.EndAsync(call.CallId);
    }

    private static Recorded<CallEndedNotification> Ended(HubConnection connection) =>
        connection.Record<CallEndedNotification>(nameof(IChatClient.CallEnded));
}
