using System.Text.Json;
using Chat.Messaging;
using StackExchange.Redis;

namespace Chat.Api.Redis;

// | Key                                                    | Type   | Value               | TTL                    |
// |--------------------------------------------------------|--------|---------------------|------------------------|
// | chat:pending:{<conversationId>}                        | set    | pending message ids | 24 h, refreshed on add |
// | chat:pending:{<conversationId>}:msg:<messageId>        | string | MessageCreatedEvent | 24 h                   |
// | chat:pending:{<conversationId>}:published:<messageId>  | string | 1 once published    | 24 h                   |
// | chat:pending:{<conversationId>}:publishing:<messageId> | string | attempts publishing | 24 h, refreshed on add |
// | chat:correlation:<senderId>:<correlationId>            | string | MessageCreatedEvent | 30 min                 |
// The braces are literal: a Redis Cluster hash tag, so one conversation's keys share a slot for MULTI and scripts.
public sealed class PendingMessageCache(IConnectionMultiplexer redis) : IPendingMessageCache
{
    public static readonly TimeSpan PendingTtl = TimeSpan.FromHours(24);
    // Longer than the consumer's 14-minute retry ceiling, so a retry after "failed" keeps the message id and the
    // EventProcessor dedupes a message that was saved after all.
    public static readonly TimeSpan CorrelationTtl = TimeSpan.FromMinutes(30);

    private const string ReserveScript = """
        local stored = redis.call('GET', KEYS[1])
        if stored then return stored end
        redis.call('SET', KEYS[1], ARGV[1], 'EX', ARGV[2])
        return ARGV[1]
        """;

    // A body that expired leaves its id in the set, whose TTL each add refreshes. The id is dropped only while the
    // body is still missing, so an add between the read and this script keeps it.
    private const string PruneScript = """
        for i, id in ipairs(ARGV) do
            if redis.call('EXISTS', KEYS[i + 1]) == 0 then redis.call('SREM', KEYS[1], id) end
        end
        """;

    // The counter is only decremented while positive: a counter deleted with its entry, or evicted, must not come
    // back as -1 without a TTL. The marker is set only while the entry exists, so it can't outlive a removal.
    private const string PublishSucceededScript = """
        if tonumber(redis.call('GET', KEYS[2]) or '0') > 0 then redis.call('DECR', KEYS[2]) end
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 1 then redis.call('SET', KEYS[3], 1, 'EX', ARGV[2]) end
        """;

    private const string PublishFailedScript = """
        local publishing = tonumber(redis.call('GET', KEYS[3]) or '0')
        if publishing > 0 then publishing = redis.call('DECR', KEYS[3]) end
        if publishing > 0 or redis.call('EXISTS', KEYS[4]) == 1 then return 0 end
        redis.call('SREM', KEYS[1], ARGV[1])
        redis.call('DEL', KEYS[2], KEYS[3], KEYS[4])
        return 1
        """;

    private const string IsPendingScript = """
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 0 then return 0 end
        if redis.call('EXISTS', KEYS[2]) == 1 then return 1 end
        redis.call('SREM', KEYS[1], ARGV[1])
        return 0
        """;

    private IDatabase Database => redis.GetDatabase();

    public static string PendingSetKey(string conversationId) => $"chat:pending:{{{conversationId}}}";

    public static string PendingBodyKey(string conversationId, string messageId) =>
        $"chat:pending:{{{conversationId}}}:msg:{messageId}";

    public static string PublishedKey(string conversationId, string messageId) =>
        $"chat:pending:{{{conversationId}}}:published:{messageId}";

    public static string PublishingKey(string conversationId, string messageId) =>
        $"chat:pending:{{{conversationId}}}:publishing:{messageId}";

    public static string CorrelationKey(string senderId, string correlationId) =>
        $"chat:correlation:{senderId}:{correlationId}";

    public Task AddAsync(MessageCreatedEvent message) => RunAsync(async () =>
    {
        var transaction = Database.CreateTransaction();
        var setKey = PendingSetKey(message.ConversationId);
        var added = transaction.SetAddAsync(setKey, message.MessageId);
        var expired = transaction.KeyExpireAsync(setKey, PendingTtl);
        var stored = transaction.StringSetAsync(
            PendingBodyKey(message.ConversationId, message.MessageId), JsonSerializer.Serialize(message), PendingTtl);
        var publishingKey = PublishingKey(message.ConversationId, message.MessageId);
        var counted = transaction.StringIncrementAsync(publishingKey);
        var counterExpired = transaction.KeyExpireAsync(publishingKey, PendingTtl);
        await transaction.ExecuteAsync();
        await Task.WhenAll(added, expired, stored, counted, counterExpired);
    });

    public Task RemoveAsync(string conversationId, string messageId) => RunAsync(async () =>
    {
        var transaction = Database.CreateTransaction();
        var removed = transaction.SetRemoveAsync(PendingSetKey(conversationId), messageId);
        var deleted = transaction.KeyDeleteAsync(
        [
            PendingBodyKey(conversationId, messageId),
            PublishingKey(conversationId, messageId),
            PublishedKey(conversationId, messageId)
        ]);
        await transaction.ExecuteAsync();
        await Task.WhenAll(removed, deleted);
    });

    public Task PublishSucceededAsync(string conversationId, string messageId) =>
        RunAsync(() => Database.ScriptEvaluateAsync(
            PublishSucceededScript,
            [
                PendingSetKey(conversationId),
                PublishingKey(conversationId, messageId),
                PublishedKey(conversationId, messageId)
            ],
            [messageId, (long)PendingTtl.TotalSeconds]));

    public Task PublishFailedAsync(string conversationId, string messageId) =>
        RunAsync(() => Database.ScriptEvaluateAsync(
            PublishFailedScript,
            [
                PendingSetKey(conversationId),
                PendingBodyKey(conversationId, messageId),
                PublishingKey(conversationId, messageId),
                PublishedKey(conversationId, messageId)
            ],
            [messageId]));

    public Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId) =>
        RunAsync<IReadOnlyList<MessageCreatedEvent>>(async () =>
        {
            var ids = await Database.SetMembersAsync(PendingSetKey(conversationId));
            if (ids.Length == 0)
                return [];

            var bodies = await Database.StringGetAsync(
                ids.Select(id => (RedisKey)PendingBodyKey(conversationId, id.ToString())).ToArray());
            var expired = ids.Where((_, index) => !bodies[index].HasValue).ToArray();
            if (expired.Length > 0)
                await Database.ScriptEvaluateAsync(
                    PruneScript,
                    [
                        PendingSetKey(conversationId),
                        ..expired.Select(id => (RedisKey)PendingBodyKey(conversationId, id.ToString()))
                    ],
                    expired);

            return bodies
                .Where(body => body.HasValue)
                .Select(body => JsonSerializer.Deserialize<MessageCreatedEvent>(body.ToString())!)
                .OrderBy(message => message.MessageId, StringComparer.Ordinal)
                .ToList();
        });

    public Task<bool> IsPendingAsync(string conversationId, string messageId) => RunAsync(async () =>
        (bool)await Database.ScriptEvaluateAsync(
            IsPendingScript, [PendingSetKey(conversationId), PendingBodyKey(conversationId, messageId)], [messageId]));

    public Task<MessageCreatedEvent?> FindCorrelationAsync(
        string senderId, string correlationId) => RunAsync(async () =>
    {
        var stored = await Database.StringGetAsync(CorrelationKey(senderId, correlationId));
        return stored.HasValue ? JsonSerializer.Deserialize<MessageCreatedEvent>(stored.ToString()) : null;
    });

    public Task<MessageCreatedEvent> ReserveCorrelationAsync(
        string senderId, string correlationId, MessageCreatedEvent candidate) => RunAsync(async () =>
    {
        var stored = await Database.ScriptEvaluateAsync(
            ReserveScript,
            [CorrelationKey(senderId, correlationId)],
            [JsonSerializer.Serialize(candidate), (long)CorrelationTtl.TotalSeconds]);
        return JsonSerializer.Deserialize<MessageCreatedEvent>(stored.ToString())!;
    });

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
            throw new PendingCacheUnavailableException(exception);
        }
    }
}
