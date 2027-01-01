using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Chat.Api.RateLimiting;

// | Key                               | Type | Fields                                         | TTL                    |
// |-----------------------------------|------|------------------------------------------------|------------------------|
// | chat:ratelimit:{<userId>}:<jar>   | hash | tokens (decimal), updatedAt (Unix ms, Redis)   | until the jar is full  |
// The braces are literal: a Redis Cluster hash tag, so one script can take from all of a user's jars.
// A missing key is a full jar. When Redis is unreachable every action is allowed.
public sealed class RedisRateLimiter(
    IConnectionMultiplexer redis,
    IOptions<RateLimitOptions> options,
    ILogger<RedisRateLimiter> logger) : IRateLimiter
{
    // Returns 0 when it took a token from every jar, otherwise the milliseconds until each empty jar holds one.
    // Redis truncates a number it returns to an integer, so the wait is rounded up first.
    private const string TakeScript = """
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local tokens = {}
        local wait = 0
        for i, key in ipairs(KEYS) do
          local capacity = tonumber(ARGV[i * 2 - 1])
          local refill = tonumber(ARGV[i * 2])
          local stored = redis.call('HMGET', key, 'tokens', 'updatedAt')
          local current = capacity
          if stored[1] then
            current = math.min(capacity, tonumber(stored[1]) + (now - tonumber(stored[2])) / refill)
          end
          tokens[i] = current
          if current < 1 then wait = math.max(wait, math.ceil((1 - current) * refill)) end
        end
        if wait > 0 then return wait end
        for i, key in ipairs(KEYS) do
          local capacity = tonumber(ARGV[i * 2 - 1])
          local refill = tonumber(ARGV[i * 2])
          local left = tokens[i] - 1
          redis.call('HSET', key, 'tokens', tostring(left), 'updatedAt', now)
          redis.call('PEXPIRE', key, math.ceil((capacity - left) * refill))
        end
        return 0
        """;

    public static string JarKey(string userId, string jar) => $"chat:ratelimit:{{{userId}}}:{jar}";

    public async Task<RateLimitDecision> TakeAsync(string userId, RateLimitedAction action)
    {
        var jars = Jars(action);
        try
        {
            var wait = (long)await redis.GetDatabase().ScriptEvaluateAsync(
                TakeScript,
                jars.Select(jar => (RedisKey)JarKey(userId, jar.Name)).ToArray(),
                jars.SelectMany(jar => new RedisValue[]
                    { jar.Options.Capacity, (long)jar.Options.RefillEvery.TotalMilliseconds }).ToArray());
            if (wait == 0)
                return RateLimitDecision.Allowed;

            logger.LogInformation("Rate limit refused {Action} for {UserId}", action, userId);
            return RateLimitDecision.Refused(TimeSpan.FromMilliseconds(wait));
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            logger.LogWarning(exception, "Rate limits unavailable; allowing {Action} for {UserId}", action, userId);
            return RateLimitDecision.Allowed;
        }
    }

    private (string Name, JarOptions Options)[] Jars(RateLimitedAction action)
    {
        var limits = options.Value;
        return action switch
        {
            RateLimitedAction.Send => [("send-burst", limits.SendBurst), ("send-hourly", limits.SendHourly)],
            RateLimitedAction.Edit => [("edit", limits.Edit)],
            RateLimitedAction.Lookup => [("lookup-minute", limits.LookupMinute), ("lookup-daily", limits.LookupDaily)],
            RateLimitedAction.NewChat => [("new-chat", limits.NewChat)],
            RateLimitedAction.Request => [("requests", limits.Requests)],
            RateLimitedAction.Typing => [("typing", limits.Typing)],
            RateLimitedAction.Call => [("call", limits.Call)],
            RateLimitedAction.CallSignal => [("call-signal", limits.CallSignal)],
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };
    }
}
