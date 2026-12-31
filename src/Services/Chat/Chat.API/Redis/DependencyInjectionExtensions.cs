using Chat.Api.Hubs;
using StackExchange.Redis;

namespace Chat.Api.Redis;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatRedis(this IServiceCollection services, string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        // The host starts while Redis is down and the multiplexer keeps reconnecting; /hc reports it.
        options.AbortOnConnectFail = false;
        // SignalR ignores RedisOptions.Configuration.ChannelPrefix when it is handed this multiplexer.
        // The prefix applies to pub/sub channel names only, not to keys.
        options.ChannelPrefix = RedisChannel.Literal(ChatHub.RedisChannelPrefix);

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
        services.AddSingleton<IPendingMessageCache, PendingMessageCache>();
        services.AddSingleton<IConversationMembershipCache, ConversationMembershipCache>();
        return services;
    }
}
