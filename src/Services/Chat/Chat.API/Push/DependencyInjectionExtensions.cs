namespace Chat.Api.Push;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatPush(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<IWebPushSender, WebPushSender>();
        services.AddSingleton<MessageNotifier>();
        return services;
    }
}
