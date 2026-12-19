using StackExchange.Redis;

namespace Chat.Api.Redis;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatRedis(this IServiceCollection services, string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        // The host starts while Redis is down and the multiplexer keeps reconnecting; /hc reports it.
        options.AbortOnConnectFail = false;

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
        return services;
    }
}
