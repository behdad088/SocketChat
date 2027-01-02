using Chat.Api.Presence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chat.Api.Calls;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatCalls(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TurnOptions>()
            .Bind(configuration.GetSection(TurnOptions.SectionName))
            .Validate(
                options => options.CredentialTtl >= TimeSpan.FromHours(1) && options.CredentialTtl <= TimeSpan.FromDays(7),
                "Turn:CredentialTtl must be between 1 hour and 7 days.")
            .Validate(
                options => options.TurnUrls.All(url => HasScheme(url, "turn:", "turns:")),
                "Turn:TurnUrls entries must start with turn: or turns:.")
            .Validate(
                options => options.StunUrls.All(url => HasScheme(url, "stun:", "stuns:")),
                "Turn:StunUrls entries must start with stun: or stuns:.")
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

    private static bool HasScheme(string url, params string[] schemes) =>
        schemes.Any(scheme => url.StartsWith(scheme, StringComparison.OrdinalIgnoreCase));
}
