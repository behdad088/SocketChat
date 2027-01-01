using Chat.Api.Presence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chat.Api.Calls;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatCalls(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TurnOptions>()
            .Bind(configuration.GetSection(TurnOptions.SectionName))
            .Validate(options => options.CredentialTtl > TimeSpan.Zero, "Turn:CredentialTtl must be positive.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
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
