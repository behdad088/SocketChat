using Chat.Api.Presence;

namespace Chat.Api.Calls;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatCalls(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TurnOptions>(configuration.GetSection(TurnOptions.SectionName));
        services.Configure<CallOptions>(configuration.GetSection(CallOptions.SectionName));
        services.AddSingleton<TurnCredentials>();
        services.AddSingleton<ICallStore, CallStore>();
        services.AddSingleton<CallEntryPublisher>();
        services.AddSingleton<CallMetrics>();
        services.AddScoped<CallNotifier>();
        services.AddSingleton<CallReferee>();
        services.AddSingleton<IConnectionLossListener>(provider => provider.GetRequiredService<CallReferee>());
        services.AddHostedService<CallSweeper>();
        return services;
    }
}
