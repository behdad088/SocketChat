using System.Text.Json;
using Chat.Messaging;
using StackExchange.Redis;

namespace Chat.Api.Redis;

// | Key                                          | Type   | Value                         | TTL                         |
// |----------------------------------------------|--------|-------------------------------|-----------------------------|
// | chat:pending:{conversationId}                | set    | pending message ids           | 24 h, refreshed on every add |
// | chat:pending:msg:{messageId}                 | string | the MessageCreatedEvent JSON  | 24 h                        |
// | chat:correlation:{senderId}:{correlationId}  | string | the MessageCreatedEvent JSON  | 10 min                      |
public sealed class PendingMessageCache(IConnectionMultiplexer redis) : IPendingMessageCache
{
    public static readonly TimeSpan PendingTtl = TimeSpan.FromHours(24);
    public static readonly TimeSpan CorrelationTtl = TimeSpan.FromMinutes(10);

    private const string ReserveScript = """
        local stored = redis.call('GET', KEYS[1])
        if stored then return stored end
        redis.call('SET', KEYS[1], ARGV[1], 'EX', ARGV[2])
        return ARGV[1]
        """;

    private IDatabase Database => redis.GetDatabase();

    public static string PendingSetKey(string conversationId) => $"chat:pending:{conversationId}";

    public static string PendingBodyKey(string messageId) => $"chat:pending:msg:{messageId}";

    public static string CorrelationKey(string senderId, string correlationId) =>
        $"chat:correlation:{senderId}:{correlationId}";

    public Task AddAsync(MessageCreatedEvent message) => RunAsync(async () =>
    {
        var transaction = Database.CreateTransaction();
        var setKey = PendingSetKey(message.ConversationId);
        var added = transaction.SetAddAsync(setKey, message.MessageId);
        var expired = transaction.KeyExpireAsync(setKey, PendingTtl);
        var stored = transaction.StringSetAsync(
            PendingBodyKey(message.MessageId), JsonSerializer.Serialize(message), PendingTtl);
        await transaction.ExecuteAsync();
        await Task.WhenAll(added, expired, stored);
    });

    public Task RemoveAsync(string conversationId, string messageId) => RunAsync(async () =>
    {
        var transaction = Database.CreateTransaction();
        var removed = transaction.SetRemoveAsync(PendingSetKey(conversationId), messageId);
        var deleted = transaction.KeyDeleteAsync(PendingBodyKey(messageId));
        await transaction.ExecuteAsync();
        await Task.WhenAll(removed, deleted);
    });

    public Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId) =>
        RunAsync<IReadOnlyList<MessageCreatedEvent>>(async () =>
        {
            var ids = await Database.SetMembersAsync(PendingSetKey(conversationId));
            if (ids.Length == 0)
                return [];

            var bodies = await Database.StringGetAsync(
                ids.Select(id => (RedisKey)PendingBodyKey(id.ToString())).ToArray());
            return bodies
                .Where(body => body.HasValue)
                .Select(body => JsonSerializer.Deserialize<MessageCreatedEvent>(body.ToString())!)
                .OrderBy(message => message.MessageId, StringComparer.Ordinal)
                .ToList();
        });

    public Task<bool> IsPendingAsync(string conversationId, string messageId) =>
        RunAsync(() => Database.SetContainsAsync(PendingSetKey(conversationId), messageId));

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
