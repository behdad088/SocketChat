using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Chat.Api.Presence;

// | Key                       | Type | Member                  | Score                   |
// |---------------------------|------|-------------------------|-------------------------|
// | chat:presence:{<userId>}  | zset | connection id           | expiry (Unix ms)        |
// | chat:presence:connections | zset | <userId>/<connectionId> | expiry (Unix ms)        |
// | chat:presence:offline-due | zset | user id                 | offline check (Unix ms) |
// A connection lives until its expiry, which each heartbeat pushes forward. The two shared sets let any instance
// expire the connections of one that died and run the offline checks it had scheduled.
public sealed class PresenceStore(
    IConnectionMultiplexer redis,
    TimeProvider timeProvider,
    IOptions<PresenceOptions> options) : IPresenceStore
{
    public const string ConnectionsKey = "chat:presence:connections";
    public const string OfflineDueKey = "chat:presence:offline-due";

    private const string ConnectScript = """
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        local live = redis.call('ZCARD', KEYS[1])
        redis.call('ZADD', KEYS[1], ARGV[2], ARGV[3])
        redis.call('PEXPIRE', KEYS[1], ARGV[4])
        return live
        """;

    private const string DisconnectScript = """
        redis.call('ZREM', KEYS[1], ARGV[2])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        return redis.call('ZCARD', KEYS[1])
        """;

    private PresenceOptions Options => options.Value;

    private IDatabase Database => redis.GetDatabase();

    public static string UserKey(string userId) => $"chat:presence:{{{userId}}}";

    public Task<bool> ConnectAsync(string userId, string connectionId) => RunAsync(async () =>
    {
        var now = Now();
        var expiry = now + (long)Options.ConnectionTtl.TotalMilliseconds;
        var live = (long)await Database.ScriptEvaluateAsync(
            ConnectScript,
            [UserKey(userId)],
            [now, expiry, connectionId, (long)Options.ConnectionTtl.TotalMilliseconds]);
        await Database.SortedSetAddAsync(ConnectionsKey, Member(userId, connectionId), expiry);
        var wasDue = await Database.SortedSetRemoveAsync(OfflineDueKey, userId);
        return live == 0 && !wasDue;
    });

    public Task DisconnectAsync(string userId, string connectionId) => RunAsync(async () =>
    {
        await Database.SortedSetRemoveAsync(ConnectionsKey, Member(userId, connectionId));
        await RemoveConnectionAsync(userId, connectionId, Now() + (long)Options.OfflineGrace.TotalMilliseconds);
    });

    // A connection the store lost (Redis restarted, or a late heartbeat let it expire) is added back as a new one.
    public async Task<IReadOnlyList<string>> RefreshAsync(IReadOnlyCollection<PresenceConnection> connections)
    {
        var refreshed = await Task.WhenAll(connections.Select(async connection =>
            (connection.UserId, CameOnline: await ConnectAsync(connection.UserId, connection.ConnectionId))));
        return refreshed.Where(result => result.CameOnline).Select(result => result.UserId).Distinct().ToList();
    }

    public Task<IReadOnlySet<string>> OnlineAmongAsync(IReadOnlyCollection<string> userIds) =>
        RunAsync<IReadOnlySet<string>>(async () =>
        {
            var now = Now();
            var counts = await Task.WhenAll(userIds.Select(async userId =>
                (UserId: userId,
                    Live: await Database.SortedSetLengthAsync(UserKey(userId), now, double.PositiveInfinity,
                        Exclude.Start))));
            return counts.Where(count => count.Live > 0).Select(count => count.UserId).ToHashSet();
        });

    public Task ExpireConnectionsAsync(int max) => RunAsync(async () =>
    {
        var now = Now();
        var expired = await Database.SortedSetRangeByScoreAsync(
            ConnectionsKey, double.NegativeInfinity, now, take: max);
        foreach (var member in expired)
        {
            if (!await Database.SortedSetRemoveAsync(ConnectionsKey, member))
                continue;

            var (userId, connectionId) = Split(member.ToString());
            await RemoveConnectionAsync(userId, connectionId, now);
        }
    });

    public Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max) =>
        RunAsync<IReadOnlyList<DueOffline>>(async () =>
        {
            var now = Now();
            var due = await Database.SortedSetRangeByScoreWithScoresAsync(
                OfflineDueKey, double.NegativeInfinity, now, take: max);
            var offline = new List<DueOffline>();
            foreach (var entry in due)
            {
                var userId = entry.Element.ToString();
                if (!await Database.SortedSetRemoveAsync(OfflineDueKey, userId))
                    continue;

                var live = await Database.SortedSetLengthAsync(
                    UserKey(userId), now, double.PositiveInfinity, Exclude.Start);
                if (live > 0)
                    continue;

                var lastOnline = DateTimeOffset.FromUnixTimeMilliseconds((long)entry.Score) - Options.OfflineGrace;
                offline.Add(new DueOffline(userId, lastOnline));
            }

            return offline;
        });

    private async Task RemoveConnectionAsync(string userId, string connectionId, long offlineDue)
    {
        var live = (long)await Database.ScriptEvaluateAsync(
            DisconnectScript, [UserKey(userId)], [Now(), connectionId]);
        if (live == 0)
            await Database.SortedSetAddAsync(OfflineDueKey, userId, offlineDue);
    }

    private long Now() => timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private static string Member(string userId, string connectionId) => $"{userId}/{connectionId}";

    private static (string UserId, string ConnectionId) Split(string member)
    {
        var separator = member.LastIndexOf('/');
        return (member[..separator], member[(separator + 1)..]);
    }

    private static async Task RunAsync(Func<Task> operation) =>
        await RunAsync(async () =>
        {
            await operation();
            return true;
        });

    private static async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            throw new PresenceUnavailableException(exception);
        }
    }
}
