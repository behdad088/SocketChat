using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Chat.Api.Presence;

// | Key                                             | Type   | Member or value                 | Score                                    |
// |-------------------------------------------------|--------|---------------------------------|------------------------------------------|
// | chat:presence:{<userId>}                        | zset   | connection id                   | expiry (Unix ms)                         |
// | chat:presence:{<userId>}:last-online            | string | last online (Unix ms)           |                                          |
// | chat:presence:{<userId>}:removed:<connectionId> | string | 1, for twice the connection TTL |                                          |
// | chat:presence:connections                       | zset   | <userId>/<connectionId>         | expiry (Unix ms)                         |
// | chat:presence:offline-due                       | zset   | <userId>, or claimed:<userId>   | check due, or end of its claim (Unix ms) |
// A connection lives until its expiry, which each heartbeat pushes forward. The two shared sets let any instance
// expire the connections of one that died and run the offline checks it had scheduled. Each script touches one hash
// slot, so the steps that span the shared sets and a user's keys are ordered to be safe to repeat instead.
public sealed class PresenceStore(
    IConnectionMultiplexer redis,
    TimeProvider timeProvider,
    IOptions<PresenceOptions> options) : IPresenceStore
{
    public const string ConnectionsKey = "chat:presence:connections";
    public const string OfflineDueKey = "chat:presence:offline-due";

    private const string ConnectScript = """
        redis.call('DEL', KEYS[2])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        local live = redis.call('ZCARD', KEYS[1])
        redis.call('ZADD', KEYS[1], ARGV[2], ARGV[3])
        redis.call('PEXPIRE', KEYS[1], ARGV[4])
        return live
        """;

    private const string DisconnectScript = """
        if redis.call('EXISTS', KEYS[3]) == 1 then
            return -1
        end
        redis.call('ZREM', KEYS[1], ARGV[2])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        local live = redis.call('ZCARD', KEYS[1])
        if live == 0 then
            redis.call('SET', KEYS[2], ARGV[3], 'PX', ARGV[4])
        end
        return live
        """;

    // A claimed check is kept under its own member, so a reconnect can tell that peers may have heard "offline".
    private const string ClaimScript = """
        local due = redis.call('ZRANGEBYSCORE', KEYS[1], '-inf', ARGV[1], 'LIMIT', 0, ARGV[2])
        local users = {}
        for _, member in ipairs(due) do
            local user = member
            if string.sub(member, 1, 8) == 'claimed:' then user = string.sub(member, 9) end
            redis.call('ZREM', KEYS[1], member)
            redis.call('ZADD', KEYS[1], ARGV[3], 'claimed:' .. user)
            table.insert(users, user)
        end
        return users
        """;

    private const string CompleteScript = """
        local score = redis.call('ZSCORE', KEYS[1], 'claimed:' .. ARGV[1])
        if score and tonumber(score) == tonumber(ARGV[2]) then
            return redis.call('ZREM', KEYS[1], 'claimed:' .. ARGV[1])
        end
        return 0
        """;

    // Queues one check per user: expiring the same connection twice, or while its check is claimed, adds nothing.
    private const string QueueScript = """
        if redis.call('ZSCORE', KEYS[1], 'claimed:' .. ARGV[1]) then return 0 end
        return redis.call('ZADD', KEYS[1], 'NX', ARGV[2], ARGV[1])
        """;

    // 2 for a claimed check, 1 for one still waiting, 0 for none.
    private const string CancelScript = """
        local claimed = redis.call('ZREM', KEYS[1], 'claimed:' .. ARGV[1])
        local waiting = redis.call('ZREM', KEYS[1], ARGV[1])
        return claimed * 2 + waiting
        """;

    private static readonly TimeSpan LastOnlineTtl = TimeSpan.FromDays(1);

    private PresenceOptions Options => options.Value;

    private IDatabase Database => redis.GetDatabase();

    public static string UserKey(string userId) => $"chat:presence:{{{userId}}}";

    private static string LastOnlineKey(string userId) => $"chat:presence:{{{userId}}}:last-online";

    private static string RemovedKey(string userId, string connectionId) =>
        $"chat:presence:{{{userId}}}:removed:{connectionId}";

    public Task<bool> ConnectAsync(string userId, string connectionId) => RunAsync(async () =>
    {
        var now = Now();
        var expiry = now + (long)Options.ConnectionTtl.TotalMilliseconds;
        var live = (long)await Database.ScriptEvaluateAsync(
            ConnectScript,
            [UserKey(userId), RemovedKey(userId, connectionId)],
            [now, expiry, connectionId, (long)Options.ConnectionTtl.TotalMilliseconds]);
        await Database.SortedSetAddAsync(ConnectionsKey, Member(userId, connectionId), expiry);
        var cancelled = (long)await Database.ScriptEvaluateAsync(CancelScript, [OfflineDueKey], [userId]);
        // A check still waiting means peers never heard "offline"; a claimed one means they may have.
        return (live == 0 && cancelled == 0) || cancelled >= 2;
    });

    public Task DisconnectAsync(string userId, string connectionId) => RunAsync(async () =>
    {
        await RemoveConnectionAsync(userId, connectionId, Now() + (long)Options.OfflineGrace.TotalMilliseconds);
        await Database.SortedSetRemoveAsync(ConnectionsKey, Member(userId, connectionId));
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

    public Task<IReadOnlyList<PresenceConnection>> ExpireConnectionsAsync(int max) =>
        RunAsync<IReadOnlyList<PresenceConnection>>(async () =>
    {
        var now = Now();
        var expired = await Database.SortedSetRangeByScoreAsync(
            ConnectionsKey, double.NegativeInfinity, now, take: max);
        var connections = new List<PresenceConnection>();
        foreach (var member in expired)
        {
            var (userId, connectionId) = Split(member.ToString());
            await RemoveConnectionAsync(userId, connectionId, now);
            await Database.SortedSetRemoveAsync(ConnectionsKey, member);
            connections.Add(new PresenceConnection(userId, connectionId));
        }

        return connections;
    });

    public Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max) =>
        RunAsync<IReadOnlyList<DueOffline>>(async () =>
        {
            var now = Now();
            var claim = now + (long)Options.OfflineClaimLease.TotalMilliseconds;
            var claimed = (RedisValue[])(await Database.ScriptEvaluateAsync(
                ClaimScript, [OfflineDueKey], [now, max, claim]))!;
            var offline = new List<DueOffline>();
            foreach (var user in claimed)
            {
                var userId = user.ToString();
                var due = new DueOffline(userId, await LastOnlineAsync(userId, now), claim);
                var live = await Database.SortedSetLengthAsync(
                    UserKey(userId), now, double.PositiveInfinity, Exclude.Start);
                if (live > 0)
                    await CompleteOfflineAsync(due);
                else
                    offline.Add(due);
            }

            return offline;
        });

    public Task CompleteOfflineAsync(DueOffline due) => RunAsync(() =>
        Database.ScriptEvaluateAsync(CompleteScript, [OfflineDueKey], [due.UserId, due.Claim]));

    private async Task<DateTimeOffset> LastOnlineAsync(string userId, long now)
    {
        var stored = await Database.StringGetAsync(LastOnlineKey(userId));
        var lastOnline = stored.TryParse(out long unixMs)
            ? unixMs
            : now - (long)Options.OfflineGrace.TotalMilliseconds;
        return DateTimeOffset.FromUnixTimeMilliseconds(lastOnline);
    }

    // Callers run this before the connection leaves the shared set, so a failure in between leaves the connection
    // to be expired again. The removal is marked last, for twice the connection TTL, longer than the member can stay
    // in the shared set: a repeat after a complete removal changes nothing, and one after a partial removal redoes it.
    // Connecting again clears the mark.
    private async Task RemoveConnectionAsync(string userId, string connectionId, long offlineDue)
    {
        var lastOnline = offlineDue - (long)Options.OfflineGrace.TotalMilliseconds;
        var live = (long)await Database.ScriptEvaluateAsync(
            DisconnectScript,
            [UserKey(userId), LastOnlineKey(userId), RemovedKey(userId, connectionId)],
            [Now(), connectionId, lastOnline, (long)LastOnlineTtl.TotalMilliseconds]);
        if (live < 0)
            return;
        if (live == 0)
            await Database.ScriptEvaluateAsync(QueueScript, [OfflineDueKey], [userId, offlineDue]);
        await Database.StringSetAsync(RemovedKey(userId, connectionId), 1, Options.ConnectionTtl * 2);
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
