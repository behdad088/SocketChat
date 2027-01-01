using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Shared.Configurations;

namespace Chat.Api.Authentication;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatAuthentication(
        this IServiceCollection services,
        ConfigurationManager configuration,
        IHostEnvironment environment)
    {
        services.TrySetConfiguration<AuthenticationConfigurations>(configuration, out var authentication);

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authentication.Authority;
                options.Audience = authentication.Audience;
                options.MapInboundClaims = false;
                if (authentication.MetadataAddress is not null)
                    options.MetadataAddress = authentication.MetadataAddress;

                options.Events = new JwtBearerEvents
                {
                    // Browsers can't set headers on WebSocket or EventSource requests, so the SignalR client sends
                    // the token as access_token. Only /hubs reads it, which keeps tokens out of REST URLs and logs.
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/hubs") &&
                            context.Request.Query.TryGetValue("access_token", out var token))
                            context.Token = token;
                        return Task.CompletedTask;
                    }
                };

                // Identity's certificate in docker compose is self-signed.
                if (environment.IsDevelopment())
                    options.BackchannelHttpHandler = new HttpClientHandler
                    {
                        ServerCertificateCustomValidationCallback =
                            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                    };
            });

        var canRead = PermissionPolicy(ChatPermissions.Read);
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ChatPolicies.CanRead, canRead);
            options.AddPolicy(ChatPolicies.CanWrite, PermissionPolicy(ChatPermissions.Write));
            options.DefaultPolicy = canRead;
        });

        return services;
    }

    // Identity issues scope as a JSON array, which arrives as one claim per scope; a space-separated
    // string is accepted too.
    private static AuthorizationPolicy PermissionPolicy(string permission) =>
        new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User
                .FindAll("scope")
                .SelectMany(scope => scope.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Contains(ChatPermissions.Scope))
            .RequireClaim(ChatPermissions.ClaimType, permission)
            .Build();
}
