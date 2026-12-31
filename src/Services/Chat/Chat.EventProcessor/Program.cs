using Chat.EventProcessor.Configurations;
using Chat.EventProcessor.Messaging;
using Chat.EventProcessor.ProfileSync;
using Chat.Storage;
using FluentValidation;
using Serilog;
using Shared.Configurations;
using Shared.HealthChecks;
using Shared.Logger;
using Shared.OpenTelemetry;

var builder = WebApplication.CreateBuilder(args);

builder.Services.TrySetConfiguration<LoggerConfigurations>(builder.Configuration, out var loggerConfigurations);
builder.Services.AddOpenTelemetryOtl("chat.eventprocessor");
builder.SetupLogging("Chat Event Processor", builder.Environment.EnvironmentName, loggerConfigurations.ElasticSearch);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddValidatorsFromAssemblies(AppDomain.CurrentDomain.GetAssemblies());

var chatDbConnectionString = builder.Configuration.GetConnectionString("ChatDB")
                             ?? throw new InvalidOperationException("Connection string 'ChatDB' is missing.");

builder.Services.AddChatStorage(chatDbConnectionString);
builder.Services.AddChatMessaging(builder.Configuration);
builder.Services.AddProfileSync(builder.Configuration, builder.Environment);
builder.Services.AddDefaultHealthChecks()
    .AddNpgSql(chatDbConnectionString, name: "postgres", tags: ["ready", "liveness"]);

var app = builder.Build();
app.MapDefaultHealthChecks();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
}

app.UseHttpsRedirection();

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


namespace Chat.EventProcessor
{
    public class Program
    {
    }
}
