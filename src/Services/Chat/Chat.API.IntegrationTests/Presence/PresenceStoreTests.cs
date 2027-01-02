using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Presence;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Reflection;
using System.Runtime.CompilerServices;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Presence;

// The store's sorted sets are shared with the fixture's hosts, whose sweepers run on the real clock. Starting the
// fake clock a day ahead keeps these tests' entries out of their reach; assertions look only at this test's users.
[Collection(ChatApiCollection.Name)]
public class PresenceStoreTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private const int Max = 1000;

    private static readonly PresenceOptions Settings = new();

    private readonly FakeTimeProvider _time = new(
        DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()));

    private ConnectionMultiplexer _redis = null!;
    private PresenceStore _store = null!;

    public async Task InitializeAsync()
    {
        _redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        _store = new PresenceStore(_redis, _time, Options.Create(Settings));
    }

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    [Fact]
    public async Task Connect_FirstConnection_ReturnsTrue()
    {
        (await _store.ConnectAsync(NewUser(), NewConnection())).ShouldBeTrue();
    }

    [Fact]
    public async Task Connect_SecondConnection_ReturnsFalse()
    {
        var user = NewUser();
        await _store.ConnectAsync(user, NewConnection());

        (await _store.ConnectAsync(user, NewConnection())).ShouldBeFalse();
    }

    [Fact]
    public async Task Disconnect_LastConnection_SchedulesOfflineAfterTheGrace()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        var disconnectedAt = _time.GetUtcNow();

        await _store.DisconnectAsync(user, connection);

        (await TakeDueAsync(user)).ShouldBeEmpty();
        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldHaveSingleItem().LastOnline.ShouldBe(disconnectedAt);
    }

    [Fact]
    public async Task Connect_DuringTheGrace_CancelsTheOfflineCheck()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        await _store.DisconnectAsync(user, connection);

        var announce = await _store.ConnectAsync(user, NewConnection());

        announce.ShouldBeFalse();
        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Disconnect_WhenTheUserScriptFails_LeavesTheConnectionForTheExpirySweep()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        var database = _redis.GetDatabase();
        await database.KeyDeleteAsync(PresenceStore.UserKey(user));
        // A string where the script expects a sorted set makes it fail with WRONGTYPE.
        await database.StringSetAsync(PresenceStore.UserKey(user), "x");

        var member = $"{user}/{connection}";
        try
        {
            await Should.ThrowAsync<PresenceUnavailableException>(() => _store.DisconnectAsync(user, connection));

            (await database.SortedSetScoreAsync(PresenceStore.ConnectionsKey, member)).ShouldNotBeNull();
        }
        finally
        {
            await database.KeyDeleteAsync(PresenceStore.UserKey(user));
            await database.SortedSetRemoveAsync(PresenceStore.ConnectionsKey, member);
        }
    }

    [Fact]
    public async Task ExpireConnections_AfterTheUserKeyExpired_StillQueuesTheOfflineCheck()
    {
        var user = NewUser();
        await _store.ConnectAsync(user, NewConnection());
        // The user key's Redis TTL is the connection TTL, so it is usually gone by the time the sweep runs.
        await _redis.GetDatabase().KeyDeleteAsync(PresenceStore.UserKey(user));
        _time.Advance(Settings.ConnectionTtl + TimeSpan.FromSeconds(1));

        var expired = await _store.ExpireConnectionsAsync(Max);

        expired.ShouldContain(connection => connection.UserId == user);
        (await TakeDueAsync(user)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Disconnect_OfAConnectionAddedBackAfterItExpired_SchedulesOffline()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        _time.Advance(Settings.ConnectionTtl + TimeSpan.FromSeconds(1));
        await _store.ExpireConnectionsAsync(Max);
        _time.Advance(Settings.OfflineGrace);
        await _store.CompleteOfflineAsync((await TakeDueAsync(user)).ShouldHaveSingleItem());
        await _store.ConnectAsync(user, connection);

        await _store.DisconnectAsync(user, connection);

        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ExpireConnections_AfterQueueingTheOfflineCheckFailed_QueuesIt()
    {
        var failing = FailingQueueRedis.Wrap(_redis);
        var store = new PresenceStore(failing, _time, Options.Create(Settings));
        var user = NewUser();
        var connection = NewConnection();
        await store.ConnectAsync(user, connection);
        await Should.ThrowAsync<PresenceUnavailableException>(() => store.DisconnectAsync(user, connection));
        _time.Advance(Settings.ConnectionTtl + TimeSpan.FromSeconds(1));

        var expired = await store.ExpireConnectionsAsync(Max);

        expired.ShouldContain(expiredConnection => expiredConnection.UserId == user);
        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ExpireConnections_OfAConnectionAlreadyDisconnected_ChangesNothing()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        await _store.DisconnectAsync(user, connection);
        _time.Advance(Settings.OfflineGrace);
        await _store.CompleteOfflineAsync((await TakeDueAsync(user)).ShouldHaveSingleItem());
        var database = _redis.GetDatabase();
        var lastOnlineKey = $"chat:presence:{{{user}}}:last-online";
        var lastOnline = await database.StringGetAsync(lastOnlineKey);
        // The shared-set removal of the disconnect failed, so the member is still there for the expiry sweep.
        await database.SortedSetAddAsync(PresenceStore.ConnectionsKey, $"{user}/{connection}", 0);
        _time.Advance(Settings.ConnectionTtl);

        await _store.ExpireConnectionsAsync(Max);

        (await database.StringGetAsync(lastOnlineKey)).ShouldBe(lastOnline);
        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ExpireConnections_DropsConnectionsWhoseHeartbeatStopped()
    {
        var user = NewUser();
        await _store.ConnectAsync(user, NewConnection());
        _time.Advance(Settings.ConnectionTtl + TimeSpan.FromSeconds(1));

        await _store.ExpireConnectionsAsync(Max);

        (await TakeDueAsync(user)).ShouldHaveSingleItem().UserId.ShouldBe(user);
        (await _store.OnlineAmongAsync([user])).ShouldBeEmpty();
    }

    [Fact]
    public async Task Refresh_KeepsAConnectionAlive()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        _time.Advance(Settings.ConnectionTtl - TimeSpan.FromSeconds(1));

        await _store.RefreshAsync([new PresenceConnection(user, connection)]);
        _time.Advance(TimeSpan.FromSeconds(2));
        await _store.ExpireConnectionsAsync(Max);

        (await TakeDueAsync(user)).ShouldBeEmpty();
        (await _store.OnlineAmongAsync([user])).ShouldBe([user]);
    }

    [Fact]
    public async Task TakeDueOffline_ReturnsEachUserOnce()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        await _store.DisconnectAsync(user, connection);
        _time.Advance(Settings.OfflineGrace);

        var taken = await Task.WhenAll(_store.TakeDueOfflineAsync(Max), _store.TakeDueOfflineAsync(Max));

        taken.SelectMany(due => due).Count(due => due.UserId == user).ShouldBe(1);
    }

    [Fact]
    public async Task TakeDueOffline_ClaimsTheCheck()
    {
        var user = await DueUserAsync();
        (await TakeDueAsync(user)).ShouldHaveSingleItem();

        (await TakeDueAsync(user)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TakeDueOffline_ReturnsAnUncompletedCheckAfterTheLease()
    {
        var user = await DueUserAsync();
        var first = (await TakeDueAsync(user)).ShouldHaveSingleItem();

        _time.Advance(Settings.OfflineClaimLease);

        (await TakeDueAsync(user)).ShouldHaveSingleItem().LastOnline.ShouldBe(first.LastOnline);
    }

    [Fact]
    public async Task CompleteOffline_RemovesTheCheck()
    {
        var user = await DueUserAsync();
        var due = (await TakeDueAsync(user)).ShouldHaveSingleItem();

        await _store.CompleteOfflineAsync(due);

        _time.Advance(Settings.OfflineClaimLease);
        (await TakeDueAsync(user)).ShouldBeEmpty();
    }

    [Fact]
    public async Task CompleteOffline_KeepsANewerCheck()
    {
        var user = await DueUserAsync();
        var due = (await TakeDueAsync(user)).ShouldHaveSingleItem();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        await _store.DisconnectAsync(user, connection);

        await _store.CompleteOfflineAsync(due);

        _time.Advance(Settings.OfflineGrace);
        (await TakeDueAsync(user)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Connect_CancelsAClaimedCheck()
    {
        var user = await DueUserAsync();
        (await TakeDueAsync(user)).ShouldHaveSingleItem();

        await _store.ConnectAsync(user, NewConnection());

        _time.Advance(Settings.OfflineClaimLease);
        (await TakeDueAsync(user)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Connect_WhileACheckIsClaimed_ComesOnline()
    {
        var user = await DueUserAsync();
        (await TakeDueAsync(user)).ShouldHaveSingleItem();

        (await _store.ConnectAsync(user, NewConnection())).ShouldBeTrue();
    }

    [Fact]
    public async Task Connect_AfterAClaimLapsed_ComesOnline()
    {
        // The sweep announced "offline" but never completed the check.
        var user = await DueUserAsync();
        (await TakeDueAsync(user)).ShouldHaveSingleItem();
        _time.Advance(Settings.OfflineClaimLease);

        (await _store.ConnectAsync(user, NewConnection())).ShouldBeTrue();
    }

    [Fact]
    public async Task ExpireConnections_ReturnsHowManyItExpired()
    {
        await _store.ConnectAsync(NewUser(), NewConnection());
        await _store.ConnectAsync(NewUser(), NewConnection());
        _time.Advance(Settings.ConnectionTtl + TimeSpan.FromSeconds(1));

        (await _store.ExpireConnectionsAsync(1)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnlineAmong_ReturnsOnlyUsersWithALiveConnection()
    {
        var online = NewUser();
        var left = NewUser();
        var never = NewUser();
        await _store.ConnectAsync(online, NewConnection());
        var connection = NewConnection();
        await _store.ConnectAsync(left, connection);
        await _store.DisconnectAsync(left, connection);

        var result = await _store.OnlineAmongAsync([online, left, never]);

        result.ShouldBe([online]);
    }

    private async Task<string> DueUserAsync()
    {
        var user = NewUser();
        var connection = NewConnection();
        await _store.ConnectAsync(user, connection);
        await _store.DisconnectAsync(user, connection);
        _time.Advance(Settings.OfflineGrace);
        return user;
    }

    private async Task<IReadOnlyList<DueOffline>> TakeDueAsync(string user) =>
        (await _store.TakeDueOfflineAsync(Max)).Where(due => due.UserId == user).ToList();

    private static string NewUser() => Guid.NewGuid().ToString();

    private static string NewConnection() => Guid.NewGuid().ToString("N");

    // Fails the first script that queues an offline check, as a Redis error between two store calls would.
    public class FailingQueueRedis : DispatchProxy
    {
        private object _inner = null!;
        private StrongBox<int> _failed = null!;

        public static IConnectionMultiplexer Wrap(IConnectionMultiplexer inner) =>
            Create<IConnectionMultiplexer>(inner, new StrongBox<int>());

        private static T Create<T>(object inner, StrongBox<int> failed) where T : class
        {
            var proxy = Create<T, FailingQueueRedis>();
            var self = (FailingQueueRedis)(object)proxy;
            self._inner = inner;
            self._failed = failed;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IConnectionMultiplexer.GetDatabase))
                return Create<IDatabase>(method.Invoke(_inner, args)!, _failed);

            if (method.Name == nameof(IDatabase.ScriptEvaluateAsync) && args![0] is string script &&
                script.Contains("'NX'") && Interlocked.Exchange(ref _failed.Value, 1) == 0)
                return Task.FromException<RedisResult>(new RedisConnectionException(
                    ConnectionFailureType.SocketFailure, "The queue script failed"));

            return method.Invoke(_inner, args);
        }
    }
}
