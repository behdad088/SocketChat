using Chat.Api.Authentication;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using StackExchange.Redis;

namespace Chat.Api.Hubs;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatHub(this IServiceCollection services)
    {
        services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
        services.AddSignalR().AddStackExchangeRedis();
        services.AddOptions<RedisOptions>()
            .Configure<IConnectionMultiplexer>((options, multiplexer) =>
                options.ConnectionFactory = _ => Task.FromResult(multiplexer));
        return services;
    }

    public static void MapChatHub(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapHub<ChatHub>(ChatHub.Path, options => options.CloseOnAuthenticationExpiration = true)
            .RequireAuthorization(ChatPolicies.CanRead);
}
