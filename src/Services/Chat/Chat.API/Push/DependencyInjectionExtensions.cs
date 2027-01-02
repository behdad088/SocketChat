namespace Chat.Api.Push;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatPush(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<IWebPushSender, WebPushSender>(client => client.Timeout = WebPushSender.Timeout);
        // Transient, so each delivery gets its own WebPushSender, and so its HttpClient, from IHttpClientFactory, whose
        // handlers rotate.
        services.AddTransient<PushDelivery>();
        services.AddScoped<MessageNotifier>();
        return services;
    }
}
