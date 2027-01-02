using Chat.Storage.Documents;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Chat.Api.Calls;

// | Key                       | Type   | Member or value                   | Score                                    |
// |---------------------------|--------|-----------------------------------|------------------------------------------|
// | chat:call:{<callId>}      | hash   | the call's fields (see Field)     |                                          |
// | chat:call:user:{<userId>} | string | the user's active call id         |                                          |
// | chat:call:deadlines       | zset   | <kind>:<callId>                   | deadline, or end of its claim (Unix ms)  |
// The hash is the truth and the deadline set only wakes the sweeper, which checks the hash before acting. Each script
// touches one hash slot; the referee orders the steps that span keys so that repeating them is safe.
public sealed class CallStore(
    IConnectionMultiplexer redis,
    TimeProvider timeProvider,
    IOptions<CallOptions> options) : ICallStore
{
    public const string DeadlinesKey = "chat:call:deadlines";

    private static class Field
    {
        public const string ConversationId = "conversationId";
        public const string CallerId = "callerId";
        public const string CalleeId = "calleeId";
        public const string State = "state";
        public const string CallerConnection = "callerConnection";
        public const string CalleeConnection = "calleeConnection";
        public const string StartedAt = "startedAt";
        public const string AcceptedAt = "acceptedAt";
        public const string ConnectedAt = "connectedAt";
        public const string AcknowledgedAt = "acknowledgedAt";
        public const string CallerLostAt = "callerLostAt";
        public const string CalleeLostAt = "calleeLostAt";
        public const string Outcome = "outcome";
        public const string Duration = "duration";
        public const string MessageId = "messageId";
        public const string EndedAt = "endedAt";
        public const string Unannounced = "unannounced";
    }

    private const string ReleaseScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then return redis.call('DEL', KEYS[1]) end
        return 0
        """;

    private const string SwapUserLockScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('SET', KEYS[1], ARGV[2], 'PX', ARGV[3])
        return 1
        """;

    private const string AcknowledgeScript = """
        if redis.call('HGET', KEYS[1], 'state') ~= ARGV[1] then return 0 end
        return redis.call('HSETNX', KEYS[1], 'acknowledgedAt', ARGV[2])
        """;

    private const string TransitionScript = """
        if redis.call('HGET', KEYS[1], 'state') ~= ARGV[1] then return 0 end
        redis.call('HSET', KEYS[1], 'state', ARGV[2], unpack(ARGV, 3))
        return 1
        """;

    // ARGV: message id, end time, the lost field OnlyIfLost names (or ''), the completed outcome, '1' to announce (else
    // '0'), then state/outcome pairs. A completed call counts whole seconds from connectedAt, or 0 if it never
    // connected.
    private const string EndScript = """
        local state = redis.call('HGET', KEYS[1], 'state')
        if not state then return false end
        local outcome = false
        for i = 6, #ARGV, 2 do
            if ARGV[i] == state then outcome = ARGV[i + 1] end
        end
        if not outcome then return false end
        if ARGV[3] ~= '' and not redis.call('HGET', KEYS[1], ARGV[3]) then return false end
        local duration = ''
        if outcome == ARGV[4] then
            local connected = redis.call('HGET', KEYS[1], 'connectedAt')
            if connected then
                duration = tostring(math.max(0, math.floor((tonumber(ARGV[2]) - tonumber(connected)) / 1000)))
            else
                duration = '0'
            end
        end
        redis.call('HSET', KEYS[1], 'state', 'ended', 'outcome', outcome, 'duration', duration,
            'messageId', ARGV[1], 'endedAt', ARGV[2])
        if ARGV[5] == '1' then redis.call('HSET', KEYS[1], 'unannounced', '1') end
        return { outcome, duration }
        """;

    // ARGV: the side's connection field, the connection id, the side's lost field, the time.
    private const string MarkLostScript = """
        local state = redis.call('HGET', KEYS[1], 'state')
        if not state or state == 'ended' then return 0 end
        if redis.call('HGET', KEYS[1], ARGV[1]) ~= ARGV[2] then return 0 end
        redis.call('HSET', KEYS[1], ARGV[3], ARGV[4])
        return 1
        """;

    // ARGV: the side's connection field, the new connection id, the side's lost field.
    private const string RejoinScript = """
        local state = redis.call('HGET', KEYS[1], 'state')
        if not state or state == 'ended' then return 0 end
        local bound = redis.call('HGET', KEYS[1], ARGV[1])
        if not bound then return 0 end
        if bound == ARGV[2] and not redis.call('HGET', KEYS[1], ARGV[3]) then return 2 end
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2])
        redis.call('HDEL', KEYS[1], ARGV[3])
        return 1
        """;

    private const string ClaimScript = """
        local due = redis.call('ZRANGEBYSCORE', KEYS[1], '-inf', ARGV[1], 'LIMIT', 0, ARGV[2])
        for _, member in ipairs(due) do
            redis.call('ZADD', KEYS[1], ARGV[3], member)
        end
        return due
        """;

    // ZSCORE answers a string, so the scores are compared as numbers.
    private const string ReleaseClaimScript = """
        local score = redis.call('ZSCORE', KEYS[1], ARGV[1])
        if score and tonumber(score) == tonumber(ARGV[2]) then return redis.call('ZREM', KEYS[1], ARGV[1]) end
        return 0
        """;

    private CallOptions Options => options.Value;

    private IDatabase Database => redis.GetDatabase();

    public static string CallKey(string callId) => $"chat:call:{{{callId}}}";

    public static string UserKey(string userId) => $"chat:call:user:{{{userId}}}";

    public Task CreateAsync(CallState call) => RunAsync(async () =>
    {
        var fields = new List<HashEntry>
        {
            new(Field.ConversationId, call.ConversationId),
            new(Field.CallerId, call.CallerId),
            new(Field.CalleeId, call.CalleeId),
            new(Field.State, call.State),
            new(Field.CallerConnection, call.CallerConnectionId),
            new(Field.StartedAt, call.StartedAt.ToUnixTimeMilliseconds())
        };
        if (call.CalleeConnectionId is { } calleeConnection)
            fields.Add(new HashEntry(Field.CalleeConnection, calleeConnection));

        var transaction = Database.CreateTransaction();
        _ = transaction.HashSetAsync(CallKey(call.CallId), fields.ToArray());
        _ = transaction.KeyExpireAsync(CallKey(call.CallId), Options.SafetyTtl);
        await transaction.ExecuteAsync();
    });

    public Task<CallState?> GetAsync(string callId) => RunAsync(async () =>
    {
        var entries = await Database.HashGetAllAsync(CallKey(callId));
        if (entries.Length == 0)
            return null;

        var fields = entries.ToDictionary(entry => entry.Name.ToString(), entry => entry.Value.ToString());
        return new CallState(
            callId,
            fields[Field.ConversationId],
            fields[Field.CallerId],
            fields[Field.CalleeId],
            fields[Field.State],
            fields[Field.CallerConnection],
            fields.GetValueOrDefault(Field.CalleeConnection),
            Time(fields[Field.StartedAt]),
            OptionalTime(fields, Field.AcceptedAt),
            OptionalTime(fields, Field.ConnectedAt),
            OptionalTime(fields, Field.AcknowledgedAt),
            OptionalTime(fields, Field.CallerLostAt),
            OptionalTime(fields, Field.CalleeLostAt),
            fields.TryGetValue(Field.Outcome, out var outcome)
                ? new CallEnding(
                    outcome,
                    int.TryParse(fields[Field.Duration], out var duration) ? duration : null,
                    fields[Field.MessageId],
                    Time(fields[Field.EndedAt]),
                    fields.ContainsKey(Field.Unannounced))
                : null);
    });

    // The holder's state is read in a separate step, because no script spans two hash slots. A call id is never
    // reused, so a holder that is gone or ended stays that way between the read and the swap.
    public Task<bool> TryLockUserAsync(string userId, string callId) => RunAsync(async () =>
    {
        if (await Database.StringSetAsync(UserKey(userId), callId, Options.SafetyTtl, When.NotExists))
            return true;

        var holder = (string?)await Database.StringGetAsync(UserKey(userId));
        if (holder is null)
            return await Database.StringSetAsync(UserKey(userId), callId, Options.SafetyTtl, When.NotExists);

        var state = (string?)await Database.HashGetAsync(CallKey(holder), Field.State);
        return (state is null or CallStates.Ended) && await SwapUserLockAsync(userId, holder, callId);
    });

    public Task<bool> TrySwapUserLockAsync(string userId, string expectedHolder, string callId) =>
        RunAsync(() => SwapUserLockAsync(userId, expectedHolder, callId));

    private async Task<bool> SwapUserLockAsync(string userId, string expectedHolder, string callId) =>
        (long)await Database.ScriptEvaluateAsync(
            SwapUserLockScript,
            [UserKey(userId)],
            [expectedHolder, callId, (long)Options.SafetyTtl.TotalMilliseconds]) == 1;

    public Task ReleaseUserAsync(string userId, string callId) => RunAsync(() =>
        Database.ScriptEvaluateAsync(ReleaseScript, [UserKey(userId)], [callId]));

    public Task<string?> ActiveCallOfAsync(string userId) => RunAsync(async () =>
        (string?)await Database.StringGetAsync(UserKey(userId)));

    public Task<bool> TryAcknowledgeAsync(string callId, DateTimeOffset at) => RunAsync(async () =>
        (long)await Database.ScriptEvaluateAsync(
            AcknowledgeScript, [CallKey(callId)], [CallStates.Ringing, at.ToUnixTimeMilliseconds()]) == 1);

    public Task<bool> TryMarkRingingAsync(string callId) =>
        TransitionAsync(callId, CallStates.Starting, CallStates.Ringing);

    public Task<bool> TryAcceptAsync(string callId, string calleeConnectionId, DateTimeOffset at) =>
        TransitionAsync(callId, CallStates.Ringing, CallStates.Connecting,
            Field.CalleeConnection, calleeConnectionId, Field.AcceptedAt, at.ToUnixTimeMilliseconds());

    public Task<bool> TryMarkConnectedAsync(string callId, DateTimeOffset at) =>
        TransitionAsync(callId, CallStates.Connecting, CallStates.Connected,
            Field.ConnectedAt, at.ToUnixTimeMilliseconds());

    public Task MarkAnnouncedAsync(string callId) => RunAsync(() =>
        Database.HashDeleteAsync(CallKey(callId), Field.Unannounced));

    public Task<CallEnding?> TryEndAsync(
        string callId, CallEndRule rule, string messageId, DateTimeOffset at, bool announce) =>
        RunAsync(async () =>
        {
            RedisValue[] arguments =
            [
                messageId,
                at.ToUnixTimeMilliseconds(),
                rule.OnlyIfLost is { } side ? LostField(side) : "",
                CallOutcomes.Completed,
                announce ? "1" : "0",
                ..rule.OutcomeByState.SelectMany(pair => new RedisValue[] { pair.Key, pair.Value })
            ];
            var result = await Database.ScriptEvaluateAsync(EndScript, [CallKey(callId)], arguments);
            if (result.IsNull)
                return null;

            var ended = (RedisValue[])result!;
            return new CallEnding(
                ended[0].ToString(),
                int.TryParse(ended[1].ToString(), out var duration) ? duration : null,
                messageId,
                DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds()),
                announce);
        });

    public Task<bool> TryMarkLostAsync(string callId, CallSide side, string connectionId, DateTimeOffset at) =>
        RunAsync(async () => (long)await Database.ScriptEvaluateAsync(
            MarkLostScript,
            [CallKey(callId)],
            [ConnectionField(side), connectionId, LostField(side), at.ToUnixTimeMilliseconds()]) == 1);

    public Task<CallRejoinResult> TryRejoinAsync(string callId, CallSide side, string connectionId) =>
        RunAsync(async () => (CallRejoinResult)(int)await Database.ScriptEvaluateAsync(
            RejoinScript, [CallKey(callId)], [ConnectionField(side), connectionId, LostField(side)]));

    public Task DeleteAsync(string callId) => RunAsync(() => Database.KeyDeleteAsync(CallKey(callId)));

    public Task ScheduleAsync(string callId, CallDeadlineKind kind, DateTimeOffset due) => RunAsync(() =>
        Database.SortedSetAddAsync(DeadlinesKey, Member(callId, kind), due.ToUnixTimeMilliseconds()));

    public Task CancelAsync(string callId, CallDeadlineKind kind) => RunAsync(() =>
        Database.SortedSetRemoveAsync(DeadlinesKey, Member(callId, kind)));

    public Task ReleaseClaimAsync(DueCallDeadline due) => RunAsync(() =>
        Database.ScriptEvaluateAsync(
            ReleaseClaimScript, [DeadlinesKey], [Member(due.CallId, due.Kind), due.ClaimedUntil]));

    public Task<IReadOnlyList<DueCallDeadline>> TakeDueAsync(int max) =>
        RunAsync<IReadOnlyList<DueCallDeadline>>(async () =>
        {
            var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            var claimedUntil = now + (long)Options.ClaimLease.TotalMilliseconds;
            var claimed = (RedisValue[])(await Database.ScriptEvaluateAsync(
                ClaimScript, [DeadlinesKey], [now, max, claimedUntil]))!;
            return claimed.Select(member => Parse(member.ToString(), claimedUntil)).OfType<DueCallDeadline>().ToList();
        });

    private Task<bool> TransitionAsync(string callId, string from, string to, params RedisValue[] fields) =>
        RunAsync(async () => (long)await Database.ScriptEvaluateAsync(
            TransitionScript, [CallKey(callId)], [from, to, ..fields]) == 1);

    private static string ConnectionField(CallSide side) =>
        side == CallSide.Caller ? Field.CallerConnection : Field.CalleeConnection;

    private static string LostField(CallSide side) =>
        side == CallSide.Caller ? Field.CallerLostAt : Field.CalleeLostAt;

    private static string Member(string callId, CallDeadlineKind kind) => $"{kind}:{callId}";

    private static DueCallDeadline? Parse(string member, long claimedUntil)
    {
        var separator = member.IndexOf(':');
        return separator > 0 && Enum.TryParse<CallDeadlineKind>(member[..separator], out var kind)
            ? new DueCallDeadline(member[(separator + 1)..], kind, claimedUntil)
            : null;
    }

    private static DateTimeOffset Time(string unixMs) => DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixMs));

    private static DateTimeOffset? OptionalTime(Dictionary<string, string> fields, string field) =>
        fields.TryGetValue(field, out var value) ? Time(value) : null;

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
            throw new CallStateUnavailableException(exception);
        }
    }
}
