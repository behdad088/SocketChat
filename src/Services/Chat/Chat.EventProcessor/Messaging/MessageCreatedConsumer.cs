using System.Diagnostics;
using Chat.Messaging;
using Chat.Storage.Commands;
using FluentValidation;
using Marten;
using MassTransit;
using Shared.OpenTelemetry;

namespace Chat.EventProcessor.Messaging;

public sealed class MessageCreatedConsumer(
    IDocumentSession session,
    PersistMessage persistMessage,
    IValidator<MessageCreatedEvent> validator,
    IChatEventPublisher publisher,
    TimeProvider timeProvider,
    Telemetry telemetry,
    ILogger<MessageCreatedConsumer> logger) : IConsumer<CloudEvent<MessageCreatedEvent>>
{
    public const string QueueName = "chat.eventprocessor.message.created";
    public const int RetryLimit = 10;

    public async Task Consume(ConsumeContext<CloudEvent<MessageCreatedEvent>> context)
    {
        var cloudEvent = context.Message;
        using var activity =
            telemetry.Tracing.StartCloudEventProcessActivity(cloudEvent, MessageCreatedEvent.ExchangeName);

        try
        {
            await ProcessAsync(cloudEvent, context.CancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            if (exception is not ValidationException && context.GetRetryAttempt() == RetryLimit)
                await TryPublishFailedAsync(cloudEvent.Data!);
            throw;
        }
    }

    private async Task ProcessAsync(CloudEvent<MessageCreatedEvent> cloudEvent, CancellationToken ct)
    {
        if (cloudEvent.Type != MessageCreatedEvent.CloudEventType)
            throw new ValidationException(
                $"CloudEvent {cloudEvent.Id} has type '{cloudEvent.Type}', expected '{MessageCreatedEvent.CloudEventType}'.");

        var @event = cloudEvent.Data
                     ?? throw new ValidationException($"CloudEvent {cloudEvent.Id} has no data.");
        await validator.ValidateAndThrowAsync(@event, ct);

        var result = await persistMessage(
            session,
            new PersistMessageParameters(
                @event.MessageId, @event.ConversationId, @event.SenderId, @event.Content, @event.RepliedTo,
                @event.CreatedAt),
            ct);
        await session.SaveChangesAsync(ct);

        var processed = result switch
        {
            PersistMessageResult.Persisted or PersistMessageResult.Duplicate =>
                Processed(@event, @event.RecipientId, MessageProcessedStatus.Persisted, null),
            PersistMessageResult.NotFound =>
                Processed(@event, null, MessageProcessedStatus.Rejected, MessageRejectionReason.NotFound),
            PersistMessageResult.NotAllowed =>
                Processed(@event, null, MessageProcessedStatus.Rejected, MessageRejectionReason.NotAllowed),
            _ => throw new InvalidOperationException($"Unexpected result {result}.")
        };
        await publisher.PublishAsync(processed, ct);

        logger.LogInformation(
            "{Status} message {MessageId} from {CloudEventType} {CloudEventId}",
            processed.Status,
            @event.MessageId,
            MessageCreatedEvent.CloudEventType,
            cloudEvent.Id);
    }

    private async Task TryPublishFailedAsync(MessageCreatedEvent @event)
    {
        try
        {
            await publisher.PublishAsync(
                Processed(@event, @event.RecipientId, MessageProcessedStatus.Failed, null), CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not publish failed for message {MessageId}", @event.MessageId);
        }
    }

    private MessageProcessedEvent Processed(
        MessageCreatedEvent @event, string? recipientId, string status, string? reason) =>
        new(@event.MessageId, @event.ConversationId, @event.SenderId, recipientId, status, reason,
            timeProvider.GetUtcNow());
}
