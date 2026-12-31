using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.ProfileSync;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddProfileSync(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddOptions<ProfileSyncOptions>()
            .Bind(configuration.GetSection(ProfileSyncOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.IdentityBaseAddress is { IsAbsoluteUri: true }, "ProfileSync:IdentityBaseAddress must be absolute.")
            .Validate(o => o.Interval >= TimeSpan.FromSeconds(1), "ProfileSync:Interval must be at least one second.")
            .Validate(o => o.FirstDelay >= TimeSpan.Zero, "ProfileSync:FirstDelay can't be negative.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IdentityAccessTokens>();
        services.AddTransient<IdentityTokenHandler>();

        services.AddHttpClient(IdentityAccessTokens.HttpClientName, ConfigureIdentityClient)
            .ConfigurePrimaryHttpMessageHandler(() => PrimaryHandler(environment));

        services.AddHttpClient<IIdentityUsers, IdentityUsersClient>(ConfigureIdentityClient)
            .AddHttpMessageHandler<IdentityTokenHandler>()
            .ConfigurePrimaryHttpMessageHandler(() => PrimaryHandler(environment));

        services.AddSingleton<IProfileSyncRound, ProfileSyncRound>();
        services.AddHostedService<ProfileSyncService>();

        return services;
    }

    private static void ConfigureIdentityClient(IServiceProvider provider, HttpClient client)
    {
        var address = provider.GetRequiredService<IOptions<ProfileSyncOptions>>().Value.IdentityBaseAddress!;
        client.BaseAddress = address.AbsoluteUri.EndsWith('/') ? address : new Uri(address.AbsoluteUri + "/");
    }

    private static HttpMessageHandler PrimaryHandler(IHostEnvironment environment) =>
        environment.IsDevelopment()
            // Identity's certificate in docker compose is self-signed.
            ? new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            }
            : new HttpClientHandler();
}
