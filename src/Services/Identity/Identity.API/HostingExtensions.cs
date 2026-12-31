using Duende.IdentityModel;
using Duende.IdentityServer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Duende.IdentityServer.Services;
using Identity.API.ApiClients.Mailtrap;
using Identity.API.Data;
using Identity.API.Models;
using Identity.API.Services;
using Identity.API.Services.EmailService;
using Identity.API.Endpoints;
using Identity.API.Messaging;
using Identity.API.Middlewares;
using Identity.API.RateLimiting;
using Identity.API.Services.Account;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Identity.API;

internal static class HostingExtensions
{
    public static WebApplication ConfigureServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddRazorPages(options =>
        {
            options.Conventions.AddPageRoute("/Account/EmailVerification/Index", "/Account/email-verification");
            options.Conventions.AddPageRoute("/Account/ResetPassword/Index", "/Account/reset-password");
        });

        builder.Services.AddIdentityRateLimits(builder.Configuration);
        builder.Services.AddMailTrapServicesApiClient(builder.Configuration);

        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseNpgsql(builder.Configuration.GetConnectionString("IdentityDB")));

        builder.Services.AddDataProtection()
            .SetApplicationName("identity-api")
            .PersistKeysToDbContext<ApplicationDbContext>();

        builder.Services.AddDbSeeder<ApplicationDbContext, UsersSeed>();

        builder.Services.AddEventPublishing(builder.Configuration);

        builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        var identityServerBuilder = builder.Services
            .AddIdentityServer(options =>
            {
                options.Events.RaiseErrorEvents = true;
                options.Events.RaiseInformationEvents = true;
                options.Events.RaiseFailureEvents = true;
                options.Events.RaiseSuccessEvents = true;

                var issuerUri = builder.Configuration["IdentityServer:IssuerUri"];
                if (!string.IsNullOrEmpty(issuerUri))
                    options.IssuerUri = issuerUri;
            })
            .AddInMemoryIdentityResources(Config.IdentityResources)
            .AddInMemoryApiScopes(Config.ApiScopes)
            .AddInMemoryApiResources(Config.ApiResources)
            .AddInMemoryClients(Clients(builder.Configuration))
            .AddAspNetIdentity<ApplicationUser>();

        // In development use an ephemeral in-memory signing key so no key material
        // is written to disk or committed to source control.
        // In production, replace this with a certificate loaded from a secrets manager
        // (e.g. Azure Key Vault) or configure Duende's automatic key management backed
        // by a database store via AddOperationalStore().
        if (builder.Environment.IsDevelopment())
            identityServerBuilder.AddDeveloperSigningCredential();

        // Accept this IdentityServer's own access tokens on local API endpoints
        // (scheme + "IdentityServerAccessToken" authorization policy).
        builder.Services.AddLocalApiAuthentication();

        // The default local API scheme only accepts tokens carrying IdentityServerApi, which the sync client's
        // token doesn't have.
        builder.Services.AddAuthentication()
            .AddLocalApi(UsersSyncEndpoints.SchemeName, options => options.ExpectedScope = Config.UsersReadScope);
        builder.Services.AddAuthorization(options => options.AddPolicy(UsersSyncEndpoints.PolicyName, policy => policy
            .AddAuthenticationSchemes(UsersSyncEndpoints.SchemeName)
            .RequireAuthenticatedUser()));

        builder.Services.AddTransient<IProfileService, ProfileService>();
        builder.Services.AddTransient<IVerificationEmailService, MailKitService>();
        builder.Services.AddScoped<IAccountService, AccountService>();
        builder.Services.AddScoped<ExternalUserProvisioner>();

        builder.Services.AddAuthentication()
            .AddGoogle(options =>
            {
                options.SignInScheme = IdentityServerConstants.ExternalCookieAuthenticationScheme;

                // register your IdentityServer with Google at https://console.developers.google.com
                // enable the Google+ API
                // set the redirect URI to https://localhost:5001/signin-google
                options.ClientId = "copy client ID from Google here";
                options.ClientSecret = "copy client secret from Google here";
                options.ClaimActions.MapJsonKey(JwtClaimTypes.EmailVerified, "email_verified");
            });

        return builder.Build();
    }

    private static IEnumerable<Duende.IdentityServer.Models.Client> Clients(IConfiguration configuration)
    {
        var profileSyncSecret = configuration["ProfileSync:ClientSecret"];
        return string.IsNullOrEmpty(profileSyncSecret)
            ? Config.Clients
            : [..Config.Clients, Config.ProfileSyncClient(profileSyncSecret)];
    }

    public static WebApplication ConfigurePipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseSerilogRequestLogging();

        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseMiddleware<PasswordGrantRateLimitMiddleware>();
        app.UseMiddleware<UserInfoVersionMiddleware>();
        app.UseIdentityServer();
        app.UseAuthorization();

        app.MapRazorPages();
        app.MapAccountEndpoints();
        app.MapUsersSyncEndpoints();

        return app;
    }
}
