using System.Diagnostics;
using Chat.Messaging;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using FluentValidation;
using Marten;
using MassTransit;
using Microsoft.Extensions.Options;
using Shared.OpenTelemetry;

namespace Chat.EventProcessor.Messaging;

public sealed class MessageCreatedConsumer(
    IDocumentStore store,
    IDocumentSession session,
    PersistMessage persistMessage,
    IValidator<MessageCreatedEvent> validator,
    IChatEventPublisher publisher,
    TimeProvider timeProvider,
    IOptions<ConsumerRetryOptions> retryOptions,
    Telemetry telemetry,
    ILogger<MessageCreatedConsumer> logger) : IConsumer<CloudEvent<MessageCreatedEvent>>
{
    public const string QueueName = "chat.eventprocessor.message.created";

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
            // GetRetryAttempt() is 0 on the first delivery and counts retries.
            if (exception is not ValidationException
                && retryOptions.Value.IsLastAttempt(exception, context.GetRetryAttempt()))
                await TryPublishLastAttemptAsync(cloudEvent.Data!);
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
                @event.CreatedAt,
                @event.Call is null
                    ? null
                    : new CallRecord
                    {
                        CallId = @event.Call.CallId,
                        Outcome = @event.Call.Outcome,
                        DurationSeconds = @event.Call.DurationSeconds
                    }),
            ct);
        await session.SaveChangesAsync(ct);

        var processed = result switch
        {
            PersistMessageResult.Persisted or PersistMessageResult.Duplicate =>
                Processed(@event, MessageProcessedStatus.Persisted, null),
            PersistMessageResult.NotFound =>
                Processed(@event, MessageProcessedStatus.Rejected, MessageRejectionReason.NotFound),
            PersistMessageResult.NotAllowed =>
                Processed(@event, MessageProcessedStatus.Rejected, MessageRejectionReason.NotAllowed),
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

    private async Task TryPublishLastAttemptAsync(MessageCreatedEvent @event)
    {
        var status = await IsSavedAsync(@event.MessageId)
            ? MessageProcessedStatus.Persisted
            : MessageProcessedStatus.Failed;
        try
        {
            await publisher.PublishAsync(Processed(@event, status, null), CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not publish {Status} for message {MessageId}", status, @event.MessageId);
        }
    }

    private async Task<bool> IsSavedAsync(string messageId)
    {
        try
        {
            // A fresh session: the consumer's own may still hold the document it failed to save.
            await using var query = store.QuerySession();
            return await query.LoadAsync<MessageDocument>(messageId, CancellationToken.None) is not null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not check whether message {MessageId} was saved", messageId);
            return false;
        }
    }

    private MessageProcessedEvent Processed(MessageCreatedEvent @event, string status, string? reason) =>
        new(@event.MessageId, @event.ConversationId, @event.SenderId, @event.RecipientId, status, reason,
            timeProvider.GetUtcNow());
}
