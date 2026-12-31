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
        services.Configure<IdentityRateLimitOptions>(configuration.GetSection(IdentityRateLimitOptions.SectionName));
        services.AddSingleton<LoginNameRateLimiter>();

        // X-Forwarded-For is trusted only from the proxies listed here: a caller reaching Identity directly could
        // otherwise pick its own address and step around every per-address limit.
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, config) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
                options.KnownProxies.Add(IPAddress.Parse(proxy));
        });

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

    private static string ClientAddress(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
