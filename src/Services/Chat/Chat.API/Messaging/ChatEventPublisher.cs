using System.Diagnostics;
using System.Net.Mime;
using Chat.Messaging;
using MassTransit;
using Shared.OpenTelemetry;

namespace Chat.Api.Messaging;

public sealed class ChatEventPublisher(IBus bus, Telemetry telemetry, TimeProvider timeProvider) : IChatEventPublisher
{
    private const string Source = "urn:socketchat:chat-api";
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent
    {
        var cloudEvent = new CloudEvent<TEvent>
        {
            Id = Guid.CreateVersion7().ToString(),
            Type = TEvent.CloudEventType,
            Source = Source,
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
