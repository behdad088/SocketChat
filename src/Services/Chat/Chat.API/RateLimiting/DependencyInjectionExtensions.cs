namespace Chat.Api.RateLimiting;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitOptions>()
            .Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .Validate(
                options => options.All().All(jar => jar.IsValid),
                "Every rate limit needs a Capacity of at least 1 and a RefillEvery of at least 1 ms.")
            .ValidateOnStart();
        services.AddSingleton<IRateLimiter, RedisRateLimiter>();
        return services;
    }
}
