using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Identity.API.Tests.Infrastructure;

// TestServer gives every request the same empty client address; this factory takes it from RemoteIpHeader.
public sealed class RateLimitApiFactory(string postgresConnection, string rabbitMqUri)
    : ApiFactory(postgresConnection, rabbitMqUri)
{
    public const string RemoteIpHeader = "X-Test-Remote-Ip";
    public const string KnownProxy = "10.0.0.10";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["RateLimits:TokenPerMinute"] = "3",
                ["RateLimits:LoginNamePerMinute"] = "2",
                ["ForwardedHeaders:KnownProxies:0"] = KnownProxy
            }));
        builder.ConfigureServices(services => services.AddTransient<IStartupFilter, RemoteIpStartupFilter>());
    }

    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                var header = context.Request.Headers[RemoteIpHeader].ToString();
                context.Connection.RemoteIpAddress = IPAddress.Parse(header.Length > 0 ? header : "10.0.0.1");
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
