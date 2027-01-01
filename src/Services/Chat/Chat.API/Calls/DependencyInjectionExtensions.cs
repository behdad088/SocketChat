namespace Chat.Api.Calls;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatCalls(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TurnOptions>(configuration.GetSection(TurnOptions.SectionName));
        services.AddSingleton<TurnCredentials>();
        services.AddSingleton<CallEntryPublisher>();
        return services;
    }
}
