using Chat.Api.Authentication;
using Chat.Api.Calls;
using Chat.Api.Configurations;
using Chat.Api.Hubs;
using Chat.Api.Messaging;
using Chat.Api.Presence;
using Chat.Api.Push;
using Chat.Api.RateLimiting;
using Chat.Api.Redis;
using Chat.Storage;
using Microsoft.Extensions.Options;
using Serilog;
using Shared.Configurations;
using Shared.Exceptions.Handler;
using Shared.HealthChecks;
using Shared.Logger;
using Shared.Middlewares;
using Shared.OpenTelemetry;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.TrySetConfiguration<LoggerConfigurations>(builder.Configuration, out var loggerConfigurations);
builder.Services.AddOpenTelemetryOtl("chat.api");
builder.SetupLogging("Chat API", builder.Environment.EnvironmentName, loggerConfigurations.ElasticSearch);

var chatDbConnectionString = builder.Configuration.GetConnectionString("ChatDB")
                             ?? throw new InvalidOperationException("Connection string 'ChatDB' is missing.");
var redisConnectionString = builder.Configuration.GetConnectionString("Redis")
                            ?? throw new InvalidOperationException("Connection string 'Redis' is missing.");

builder.Services.AddChatStorage(chatDbConnectionString);
builder.Services.AddChatRedis(redisConnectionString);
builder.Services.AddChatRateLimits(builder.Configuration);
builder.Services.AddChatHub();
builder.Services.AddChatPresence(builder.Configuration);
builder.Services.AddChatPush(builder.Configuration);
builder.Services.AddChatCalls(builder.Configuration);
builder.Services.AddChatMessaging(builder.Configuration);
builder.Services.AddChatAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddDefaultHealthChecks()
    .AddNpgSql(chatDbConnectionString, name: "postgres", tags: ["ready", "liveness"])
    .AddRedis(services => services.GetRequiredService<IConnectionMultiplexer>(), name: "redis", tags: ["ready", "liveness"]);
builder.Services.AddFastEndpoints();
var app = builder.Build();

if (!app.Services.GetRequiredService<IOptions<WebPushOptions>>().Value.IsConfigured)
    app.Logger.LogWarning("WebPush is not configured: browser notifications are off");
var turn = app.Services.GetRequiredService<IOptions<TurnOptions>>().Value;
if (!turn.IsConfigured)
    app.Logger.LogWarning("TURN is not configured: voice calls are off");
if (turn.Secret == TurnOptions.DevelopmentSecret && (!app.Environment.IsDevelopment() || !turn.IsLocalOnly))
    app.Logger.LogWarning("TURN uses the development secret: set Turn__Secret and coturn's static-auth-secret");

if (app.Environment.IsDevelopment())
{
}

app.UseTraceIdentifierHeader();
app.MapDefaultHealthChecks();
app.UseHttpsRedirection();
app.UseProblemDetailsResponseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapChatHub();

app.UseFastEndpoints(c =>
{
    c.Endpoints.Configurator = endpoint => endpoint.PreProcessor<RequestRateLimit>(FastEndpoints.Order.Before);
    c.Versioning.Prefix = "v";
    c.Versioning.PrependToRoute = true;
    c.Versioning.DefaultVersion = 1;
    c.Serializer.Options.PropertyNamingPolicy = null;
    c.Serializer.Options.AllowOutOfOrderMetadataProperties = true;
});

try
{
    await app.RunAsync();
}
catch (Exception e)
{
    Log.Fatal(e,"Unhandled Exception");
}
finally
{
    Log.Information("Log Complete");
    Log.CloseAndFlush();
}

namespace Chat.Api
{
    public class Program
    {
    }
}
