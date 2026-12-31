using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Identity.API.RateLimiting;

public static class IdentityRateLimits
{
    public static readonly PathString TokenPath = "/connect/token";

    public static IServiceCollection AddIdentityRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IdentityRateLimitOptions>()
            .Bind(configuration.GetSection(IdentityRateLimitOptions.SectionName))
            .Validate(
                options => options.TokenPerMinute >= 1 && options.LoginNamePerMinute >= 1,
                "RateLimits:TokenPerMinute and RateLimits:LoginNamePerMinute must be at least 1.")
            .ValidateOnStart();
        services.AddSingleton<LoginNameRateLimiter>();

        // X-Forwarded-For is trusted only from the proxies listed here: a caller reaching Identity directly could
        // otherwise pick its own address and step around every per-address limit.
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                foreach (var proxy in KnownProxies(config))
                    if (IPAddress.TryParse(proxy, out var address))
                        options.KnownProxies.Add(address);
            })
            .Validate<IConfiguration>(
                (_, config) => KnownProxies(config).All(proxy => IPAddress.TryParse(proxy, out IPAddress? _)),
                "Every ForwardedHeaders:KnownProxies entry must be an IP address.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Partitioned by client address: the limiter runs before authentication, so a shared window would let
            // one anonymous caller lock everyone out.
            AddPerClientWindow(options, "login", 10);
            AddPerClientWindow(options, "register", 5);
            AddPerClientWindow(options, "forgot-password", 5);
            AddPerClientWindow(options, "reset-password", 10);
            AddPerClientWindow(options, "email-verification", 10);
            AddPerClientWindow(options, "profile", 10);
            AddPerClientWindow(options, "delete-account", 5);
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.Equals(TokenPath)
                    ? RateLimitPartition.GetFixedWindowLimiter(ClientAddress(context), _ => Window(context
                        .RequestServices.GetRequiredService<IOptions<IdentityRateLimitOptions>>().Value.TokenPerMinute))
                    : RateLimitPartition.GetNoLimiter(string.Empty));
        });
        return services;
    }

    public static FixedWindowRateLimiterOptions Window(int permitLimit) => new()
    {
        PermitLimit = permitLimit,
        Window = TimeSpan.FromMinutes(1),
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        QueueLimit = 0
    };

    private static void AddPerClientWindow(RateLimiterOptions options, string policy, int permitLimit) =>
        options.AddPolicy(policy, context =>
            RateLimitPartition.GetFixedWindowLimiter(ClientAddress(context), _ => Window(permitLimit)));

    private static string[] KnownProxies(IConfiguration configuration) =>
        configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];

    private static string ClientAddress(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
