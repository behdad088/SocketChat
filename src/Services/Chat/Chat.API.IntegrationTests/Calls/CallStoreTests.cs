using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Storage.Documents;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Calls;

// The deadline set is shared with the fixture's hosts, whose sweepers run on the real clock. Starting the fake clock a
// day ahead keeps these tests' deadlines out of their reach; assertions look only at this test's calls.
[Collection(ChatApiCollection.Name)]
public class CallStoreTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private const int Max = 1000;

    private static readonly CallOptions Settings = new() { ClaimLease = TimeSpan.FromSeconds(10) };

    private static readonly CallEndRule EndByCaller = new(new Dictionary<string, string>
    {
        [CallStates.Ringing] = CallOutcomes.Missed,
        [CallStates.Connecting] = CallOutcomes.Completed,
        [CallStates.Connected] = CallOutcomes.Completed
    });

    private readonly FakeTimeProvider _time = new(
        DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()));

    private ConnectionMultiplexer _redis = null!;
    private CallStore _store = null!;

    public async Task InitializeAsync()
    {
        _redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        _store = new CallStore(_redis, _time, Options.Create(Settings));
    }

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    [Fact]
    public async Task TryLockUser_ForASecondCall_Fails()
    {
        var user = NewUser();
        var first = (await RingingCallAsync()).CallId;

        (await _store.TryLockUserAsync(user, first)).ShouldBeTrue();
        (await _store.TryLockUserAsync(user, NewCallId())).ShouldBeFalse();

        (await _store.ActiveCallOfAsync(user)).ShouldBe(first);
    }

    [Fact]
    public async Task TryLockUser_WhenTheHeldCallIsGone_TakesTheLock()
    {
        var user = NewUser();
        await _store.TryLockUserAsync(user, NewCallId());
        var next = NewCallId();

        (await _store.TryLockUserAsync(user, next)).ShouldBeTrue();

        (await _store.ActiveCallOfAsync(user)).ShouldBe(next);
        var ttl = (await _redis.GetDatabase().KeyTimeToLiveAsync(CallStore.UserKey(user))).ShouldNotBeNull();
        ttl.ShouldBeGreaterThan(TimeSpan.Zero);
        ttl.ShouldBeLessThanOrEqualTo(Settings.SafetyTtl);
    }

    [Fact]
    public async Task TryLockUser_WhenTheHeldCallHasEnded_TakesTheLock()
    {
        var user = NewUser();
        var held = await RingingCallAsync();
        await _store.TryLockUserAsync(user, held.CallId);
        await _store.TryEndAsync(held.CallId, EndByCaller, NewCallId(), Now(), announce: false);
        var next = NewCallId();

        (await _store.TryLockUserAsync(user, next)).ShouldBeTrue();

        (await _store.ActiveCallOfAsync(user)).ShouldBe(next);
    }

    [Theory]
    [InlineData(CallStates.Starting)]
    [InlineData(CallStates.Connected)]
    public async Task TryLockUser_WhileTheHeldCallIsLive_Fails(string state)
    {
        var user = NewUser();
        var held = await CallInAsync(state);
        await _store.TryLockUserAsync(user, held.CallId);

        (await _store.TryLockUserAsync(user, NewCallId())).ShouldBeFalse();

        (await _store.ActiveCallOfAsync(user)).ShouldBe(held.CallId);
    }

    [Fact]
    public async Task TryLockUser_WhenTheLockChangedAfterTheRead_Fails()
    {
        var user = NewUser();
        var gone = NewCallId();
        await _store.TryLockUserAsync(user, gone);
        var live = await RingingCallAsync();
        await _redis.GetDatabase().StringSetAsync(CallStore.UserKey(user), live.CallId);

        (await _store.TrySwapUserLockAsync(user, gone, NewCallId())).ShouldBeFalse();

        (await _store.ActiveCallOfAsync(user)).ShouldBe(live.CallId);
    }

    [Fact]
    public async Task ReleaseUser_ForAnotherCall_KeepsTheLock()
    {
        var user = NewUser();
        var first = NewCallId();
        await _store.TryLockUserAsync(user, first);

        await _store.ReleaseUserAsync(user, NewCallId());

        (await _store.ActiveCallOfAsync(user)).ShouldBe(first);
    }

    [Fact]
    public async Task ReleaseUser_ForItsCall_FreesTheUser()
    {
        var user = NewUser();
        var call = NewCallId();
        await _store.TryLockUserAsync(user, call);

        await _store.ReleaseUserAsync(user, call);

        (await _store.ActiveCallOfAsync(user)).ShouldBeNull();
    }

    [Fact]
    public async Task Create_ThenGet_ReturnsTheCall()
    {
        var call = await RingingCallAsync();

        var stored = (await _store.GetAsync(call.CallId)).ShouldNotBeNull();

        stored.ShouldBe(call);
    }

    [Fact]
    public async Task Get_UnknownCall_ReturnsNull()
    {
        (await _store.GetAsync(NewCallId())).ShouldBeNull();
    }

    [Fact]
    public async Task TryAcknowledge_OnlyTheFirstWhileRinging()
    {
        var call = await RingingCallAsync();

        (await _store.TryAcknowledgeAsync(call.CallId, Now())).ShouldBeTrue();
        (await _store.TryAcknowledgeAsync(call.CallId, Now())).ShouldBeFalse();
    }

    [Fact]
    public async Task TryAccept_Twice_AcceptsOnce()
    {
        var call = await RingingCallAsync();

        (await _store.TryAcceptAsync(call.CallId, "connection-1", Now())).ShouldBeTrue();
        (await _store.TryAcceptAsync(call.CallId, "connection-2", Now())).ShouldBeFalse();

        var stored = (await _store.GetAsync(call.CallId)).ShouldNotBeNull();
        stored.State.ShouldBe(CallStates.Connecting);
        stored.CalleeConnectionId.ShouldBe("connection-1");
        stored.AcceptedAt.ShouldBe(Now());
    }

    [Fact]
    public async Task TryMarkRinging_FromStarting_Rings()
    {
        var call = await CallInAsync(CallStates.Starting);

        (await _store.TryMarkRingingAsync(call.CallId)).ShouldBeTrue();

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().State.ShouldBe(CallStates.Ringing);
    }

    [Fact]
    public async Task TryAccept_WhileStarting_Fails()
    {
        var call = await CallInAsync(CallStates.Starting);

        (await _store.TryAcceptAsync(call.CallId, "test-connection", Now())).ShouldBeFalse();

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().State.ShouldBe(CallStates.Starting);
    }

    [Fact]
    public async Task TryMarkConnected_OnlyWhileConnecting()
    {
        var call = await RingingCallAsync();
        (await _store.TryMarkConnectedAsync(call.CallId, Now())).ShouldBeFalse();
        await _store.TryAcceptAsync(call.CallId, "connection", Now());

        (await _store.TryMarkConnectedAsync(call.CallId, Now())).ShouldBeTrue();
        (await _store.TryMarkConnectedAsync(call.CallId, Now())).ShouldBeFalse();

        var stored = (await _store.GetAsync(call.CallId)).ShouldNotBeNull();
        stored.State.ShouldBe(CallStates.Connected);
        stored.ConnectedAt.ShouldBe(Now());
    }

    [Fact]
    public async Task TryEnd_Announced_StoresUnannouncedUntilMarked()
    {
        var call = await RingingCallAsync();

        var ending = await _store.TryEndAsync(call.CallId, EndByCaller, NewCallId(), Now(), announce: true);

        ending.ShouldNotBeNull().Unannounced.ShouldBeTrue();
        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().Ending.ShouldNotBeNull().Unannounced.ShouldBeTrue();
        await _store.MarkAnnouncedAsync(call.CallId);
        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().Ending.ShouldNotBeNull().Unannounced.ShouldBeFalse();
    }

    [Fact]
    public async Task Get_WithoutTheUnannouncedField_ReadsAsAnnounced()
    {
        var call = await RingingCallAsync();

        await _store.TryEndAsync(call.CallId, EndByCaller, NewCallId(), Now(), announce: false);

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().Ending.ShouldNotBeNull().Unannounced.ShouldBeFalse();
    }

    [Fact]
    public async Task TryEnd_Twice_EndsOnce()
    {
        var call = await RingingCallAsync();
        var first = NewCallId();

        var ending = await _store.TryEndAsync(call.CallId, EndByCaller, first, Now(), announce: false);
        var second = await _store.TryEndAsync(call.CallId, EndByCaller, NewCallId(), Now(), announce: false);

        ending.ShouldBe(new CallEnding(CallOutcomes.Missed, null, first, Now()));
        second.ShouldBeNull();
        var stored = (await _store.GetAsync(call.CallId)).ShouldNotBeNull();
        stored.State.ShouldBe(CallStates.Ended);
        stored.Ending.ShouldBe(ending);
    }

    [Fact]
    public async Task TryEnd_Completed_CountsWholeSecondsFromConnected()
    {
        var call = await RingingCallAsync();
        await _store.TryAcceptAsync(call.CallId, "connection", Now());
        await _store.TryMarkConnectedAsync(call.CallId, Now());

        var ending = await _store.TryEndAsync(
            call.CallId, EndByCaller, NewCallId(), Now().AddMilliseconds(252_900), announce: false);

        ending.ShouldNotBeNull().Outcome.ShouldBe(CallOutcomes.Completed);
        ending.DurationSeconds.ShouldBe(252);
    }

    [Fact]
    public async Task TryEnd_AcceptedButNeverConnected_CompletedWithZero()
    {
        var call = await RingingCallAsync();
        await _store.TryAcceptAsync(call.CallId, "connection", Now());

        var ending = await _store.TryEndAsync(call.CallId, EndByCaller, NewCallId(), Now().AddSeconds(5), announce: false);

        ending.ShouldNotBeNull().Outcome.ShouldBe(CallOutcomes.Completed);
        ending.DurationSeconds.ShouldBe(0);
    }

    [Fact]
    public async Task TryEnd_StateNotInTheRule_ReturnsNull()
    {
        var call = await RingingCallAsync();
        await _store.TryAcceptAsync(call.CallId, "connection", Now());
        var ringOnly = new CallEndRule(new Dictionary<string, string> { [CallStates.Ringing] = CallOutcomes.Missed });

        (await _store.TryEndAsync(call.CallId, ringOnly, NewCallId(), Now(), announce: false)).ShouldBeNull();

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().State.ShouldBe(CallStates.Connecting);
    }

    [Fact]
    public async Task TryEnd_UnknownCall_ReturnsNull()
    {
        (await _store.TryEndAsync(NewCallId(), EndByCaller, NewCallId(), Now(), announce: false)).ShouldBeNull();
    }

    [Fact]
    public async Task TryEnd_OnlyIfLost_WhileLost_Ends()
    {
        var call = await RingingCallAsync();
        await _store.TryMarkLostAsync(call.CallId, CallSide.Caller, call.CallerConnectionId, Now());

        var ending = await _store.TryEndAsync(
            call.CallId, EndByCaller with { OnlyIfLost = CallSide.Caller }, NewCallId(), Now(), announce: false);

        ending.ShouldNotBeNull();
    }

    [Fact]
    public async Task TryRejoin_FromTheBoundConnectionWhileNotLost_IsUnchanged()
    {
        var call = await RingingCallAsync();

        (await _store.TryRejoinAsync(call.CallId, CallSide.Caller, call.CallerConnectionId))
            .ShouldBe(CallRejoinResult.Unchanged);
    }

    [Fact]
    public async Task TryEnd_OnlyIfLost_AfterARejoin_ReturnsNull()
    {
        var call = await RingingCallAsync();
        await _store.TryMarkLostAsync(call.CallId, CallSide.Caller, call.CallerConnectionId, Now());
        (await _store.TryRejoinAsync(call.CallId, CallSide.Caller, "new-connection")).ShouldBe(CallRejoinResult.Rebound);

        var ending = await _store.TryEndAsync(
            call.CallId, EndByCaller with { OnlyIfLost = CallSide.Caller }, NewCallId(), Now(), announce: false);

        ending.ShouldBeNull();
        var stored = (await _store.GetAsync(call.CallId)).ShouldNotBeNull();
        stored.CallerConnectionId.ShouldBe("new-connection");
        stored.CallerLostAt.ShouldBeNull();
    }

    [Fact]
    public async Task TryMarkLost_TheBoundConnection_RecordsWhen()
    {
        var call = await RingingCallAsync();

        (await _store.TryMarkLostAsync(call.CallId, CallSide.Caller, call.CallerConnectionId, Now())).ShouldBeTrue();

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().CallerLostAt.ShouldBe(Now());
    }

    [Fact]
    public async Task TryMarkLost_WithAnotherConnection_ChangesNothing()
    {
        var call = await RingingCallAsync();

        (await _store.TryMarkLostAsync(call.CallId, CallSide.Caller, "other-connection", Now())).ShouldBeFalse();

        (await _store.GetAsync(call.CallId)).ShouldNotBeNull().CallerLostAt.ShouldBeNull();
    }

    [Fact]
    public async Task TryMarkLost_AnUnboundCallee_ChangesNothing()
    {
        var call = await RingingCallAsync();

        (await _store.TryMarkLostAsync(call.CallId, CallSide.Callee, "connection", Now())).ShouldBeFalse();
    }

    [Fact]
    public async Task TryRejoin_AnEndedCall_Fails()
    {
        var call = await RingingCallAsync();
        await _store.TryEndAsync(call.CallId, EndByCaller, NewCallId(), Now(), announce: false);

        (await _store.TryRejoinAsync(call.CallId, CallSide.Caller, "new-connection")).ShouldBe(CallRejoinResult.NotFound);
    }

    [Fact]
    public async Task TryRejoin_AnUnboundCallee_Fails()
    {
        var call = await RingingCallAsync();

        (await _store.TryRejoinAsync(call.CallId, CallSide.Callee, "new-connection")).ShouldBe(CallRejoinResult.NotFound);
    }

    [Fact]
    public async Task Delete_RemovesTheCall()
    {
        var call = await RingingCallAsync();

        await _store.DeleteAsync(call.CallId);

        (await _store.GetAsync(call.CallId)).ShouldBeNull();
    }

    [Fact]
    public async Task ReleaseClaim_WhileClaimed_RemovesTheDeadline()
    {
        var call = NewCallId();
        await _store.ScheduleAsync(call, CallDeadlineKind.Ring, Now());
        var due = (await TakeDueAsync(call)).ShouldHaveSingleItem();

        await _store.ReleaseClaimAsync(due);

        (await ScoreAsync(call, CallDeadlineKind.Ring)).ShouldBeNull();
    }

    [Fact]
    public async Task ReleaseClaim_AfterTheDeadlineWasRescheduled_KeepsIt()
    {
        var call = NewCallId();
        await _store.ScheduleAsync(call, CallDeadlineKind.RejoinCaller, Now());
        var due = (await TakeDueAsync(call)).ShouldHaveSingleItem();
        await _store.ScheduleAsync(call, CallDeadlineKind.RejoinCaller, Now().AddSeconds(30));

        await _store.ReleaseClaimAsync(due);

        (await ScoreAsync(call, CallDeadlineKind.RejoinCaller)).ShouldBe(Now().AddSeconds(30).ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task TakeDue_ReturnsOnlyDueDeadlines()
    {
        var due = NewCallId();
        var later = NewCallId();
        await _store.ScheduleAsync(due, CallDeadlineKind.Ring, Now());
        await _store.ScheduleAsync(later, CallDeadlineKind.Ring, Now().AddSeconds(1));

        var taken = await TakeDueAsync(due, later);

        taken.ShouldBe([new DueCallDeadline(due, CallDeadlineKind.Ring, ClaimedUntil())]);
    }

    [Fact]
    public async Task TakeDue_KeepsEachKindApart()
    {
        var call = NewCallId();
        await _store.ScheduleAsync(call, CallDeadlineKind.Ring, Now());
        await _store.ScheduleAsync(call, CallDeadlineKind.Push, Now());

        var taken = await TakeDueAsync(call);

        taken.ShouldBe(
            [
                new DueCallDeadline(call, CallDeadlineKind.Ring, ClaimedUntil()),
                new DueCallDeadline(call, CallDeadlineKind.Push, ClaimedUntil())
            ],
            ignoreOrder: true);
    }

    [Fact]
    public async Task TakeDue_TwoTakersAtOnce_ClaimEachDeadlineOnce()
    {
        var calls = Enumerable.Range(0, 20).Select(_ => NewCallId()).ToList();
        foreach (var call in calls)
            await _store.ScheduleAsync(call, CallDeadlineKind.Entry, Now());

        var taken = await Task.WhenAll(_store.TakeDueAsync(Max), _store.TakeDueAsync(Max));

        taken.SelectMany(due => due).Select(due => due.CallId).Where(calls.Contains)
            .ShouldBe(calls, ignoreOrder: true);
    }

    [Fact]
    public async Task TakeDue_AClaimedDeadline_ComesDueAgainAfterTheLease()
    {
        var call = NewCallId();
        await _store.ScheduleAsync(call, CallDeadlineKind.Entry, Now());
        (await TakeDueAsync(call)).ShouldHaveSingleItem();
        (await TakeDueAsync(call)).ShouldBeEmpty();

        _time.Advance(Settings.ClaimLease);

        (await TakeDueAsync(call)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Cancel_RemovesTheDeadline()
    {
        var call = NewCallId();
        await _store.ScheduleAsync(call, CallDeadlineKind.Ring, Now());

        await _store.CancelAsync(call, CallDeadlineKind.Ring);

        (await TakeDueAsync(call)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Keys_HaveTheSafetyTtl()
    {
        var call = await RingingCallAsync();
        await _store.TryLockUserAsync(call.CallerId, call.CallId);

        var database = _redis.GetDatabase();
        var minimum = Settings.SafetyTtl - TimeSpan.FromMinutes(1);
        (await database.KeyTimeToLiveAsync(CallStore.CallKey(call.CallId))).ShouldNotBeNull().ShouldBeGreaterThan(minimum);
        (await database.KeyTimeToLiveAsync(CallStore.UserKey(call.CallerId))).ShouldNotBeNull().ShouldBeGreaterThan(minimum);
    }

    private Task<CallState> RingingCallAsync() => CallInAsync(CallStates.Ringing);

    private async Task<CallState> CallInAsync(string state)
    {
        var call = new CallState(
            NewCallId(), NewCallId(), NewUser(), NewUser(), state, "caller-connection", null,
            Now(), null, null, null, null, null, null);
        await _store.CreateAsync(call);
        return call;
    }

    private async Task<List<DueCallDeadline>> TakeDueAsync(params string[] callIds) =>
        (await _store.TakeDueAsync(Max)).Where(due => callIds.Contains(due.CallId)).ToList();

    private DateTimeOffset Now() => _time.GetUtcNow();

    private long ClaimedUntil() => (Now() + Settings.ClaimLease).ToUnixTimeMilliseconds();

    private Task<double?> ScoreAsync(string callId, CallDeadlineKind kind) =>
        _redis.GetDatabase().SortedSetScoreAsync(CallStore.DeadlinesKey, $"{kind}:{callId}");

    private static string NewUser() => Guid.NewGuid().ToString();

    private static string NewCallId() => Ulid.NewUlid().ToString();
}
