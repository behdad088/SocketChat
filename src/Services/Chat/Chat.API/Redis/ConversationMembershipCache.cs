using System.Text.Json;
using StackExchange.Redis;

namespace Chat.Api.Redis;

// | Key                                  | Type   | Value                         | TTL                         |
// |--------------------------------------|--------|-------------------------------|-----------------------------|
// | chat:conversation:{<conversationId>} | string | JSON array of participant ids | 30 days, refreshed on reads |
// A conversation's participants never change, so an entry is never invalidated; the TTL only bounds memory.
public sealed class ConversationMembershipCache(IConnectionMultiplexer redis) : IConversationMembershipCache
{
    public static readonly TimeSpan Ttl = TimeSpan.FromDays(30);

    private IDatabase Database => redis.GetDatabase();

    public static string Key(string conversationId) => $"chat:conversation:{{{conversationId}}}";

    public Task<IReadOnlyList<string>?> GetAsync(string conversationId) => RunAsync(async () =>
    {
        var stored = await Database.StringGetSetExpiryAsync(Key(conversationId), Ttl);
        return stored.IsNull ? null : JsonSerializer.Deserialize<IReadOnlyList<string>>(stored.ToString());
    });

    public Task SetAsync(string conversationId, IReadOnlyList<string> participants) => RunAsync(() =>
        Database.StringSetAsync(Key(conversationId), JsonSerializer.Serialize(participants), Ttl));

    private static async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            throw new MembershipCacheUnavailableException(exception);
        }
    }
}
