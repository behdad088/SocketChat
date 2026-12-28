using System.Diagnostics;
using System.Net.Mime;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared.OpenTelemetry;

namespace Chat.Messaging;

public sealed class ChatEventPublisher(IBus bus, Telemetry telemetry, TimeProvider timeProvider, string source)
    : IChatEventPublisher
{
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent
    {
        var cloudEvent = new CloudEvent<TEvent>
        {
            Id = Guid.CreateVersion7().ToString(),
            Type = TEvent.CloudEventType,
            Source = source,
            SpecVersion = "1.0",
            DataContentType = MediaTypeNames.Application.Json,
            Time = timeProvider.GetUtcNow(),
            Data = @event
        };
        using var activity = telemetry.Tracing.StartCloudEventPublishActivity(cloudEvent, TEvent.ExchangeName);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PublishTimeout);

        try
        {
            await bus.Publish(cloudEvent, timeout.Token);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            throw;
        }
    }
}

public static class ChatEventPublisherRegistration
{
    public static IServiceCollection AddChatEventPublisher(this IServiceCollection services, string source)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IChatEventPublisher>(provider =>
            ActivatorUtilities.CreateInstance<ChatEventPublisher>(provider, source));
        return services;
    }
}
