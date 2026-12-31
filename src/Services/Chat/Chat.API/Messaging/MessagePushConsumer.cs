using System.Diagnostics;
using Chat.Api.Push;
using Chat.Messaging;
using FluentValidation;
using MassTransit;
using Shared.OpenTelemetry;

namespace Chat.Api.Messaging;

public sealed class MessagePushConsumer(
    IValidator<MessageProcessedEvent> validator,
    MessageNotifier notifier,
    Telemetry telemetry) : IConsumer<CloudEvent<MessageProcessedEvent>>
{
    // Bound to the same exchange as MessageProcessedConsumer's queue, so a slow push service never holds up the
    // hub notifications. Every Chat.API instance consumes from this one queue.
    public const string QueueName = "chat.api.message.processed.push";

    public async Task Consume(ConsumeContext<CloudEvent<MessageProcessedEvent>> context)
    {
        var cloudEvent = context.Message;
        using var activity =
            telemetry.Tracing.StartCloudEventProcessActivity(cloudEvent, MessageProcessedEvent.ExchangeName);

        try
        {
            var @event = await validator.ValidatedDataAsync(cloudEvent, context.CancellationToken);
            await notifier.NotifyAsync(@event, context.CancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            throw;
        }
    }
}
