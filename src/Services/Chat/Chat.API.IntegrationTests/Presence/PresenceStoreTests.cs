using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Presence;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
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
}
