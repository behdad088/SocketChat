using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chat.Api.Presence;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatPresence(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PresenceOptions>(configuration.GetSection(PresenceOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ConnectionRegistry>();
        services.AddSingleton<IPresenceStore, PresenceStore>();
        services.AddSingleton<PresenceAnnouncer>();
        services.AddHostedService<PresenceService>();
        return services;
    }
}
