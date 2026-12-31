using System.Diagnostics;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Chat.Messaging;
using FluentValidation;
using MassTransit;
using Microsoft.AspNetCore.SignalR;
using Shared.OpenTelemetry;

namespace Chat.Api.Messaging;

public sealed class MessageProcessedConsumer(
    IHubContext<ChatHub, IChatClient> hub,
    IValidator<MessageProcessedEvent> validator,
    IPendingMessageCache pendingCache,
    Telemetry telemetry,
    ILogger<MessageProcessedConsumer> logger) : IConsumer<CloudEvent<MessageProcessedEvent>>
{
    public async Task Consume(ConsumeContext<CloudEvent<MessageProcessedEvent>> context)
    {
        var cloudEvent = context.Message;
        using var activity =
            telemetry.Tracing.StartCloudEventProcessActivity(cloudEvent, MessageProcessedEvent.ExchangeName);

        try
        {
            await ProcessAsync(cloudEvent, context.CancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            throw;
        }
    }

    private async Task ProcessAsync(CloudEvent<MessageProcessedEvent> cloudEvent, CancellationToken ct)
    {
        var @event = await validator.ValidatedDataAsync(cloudEvent, ct);

        try
        {
            await pendingCache.RemoveAsync(@event.ConversationId, @event.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not remove pending message {MessageId}", @event.MessageId);
        }

        var clients = @event.RecipientId is null
            ? hub.Clients.User(@event.SenderId)
            : hub.Clients.Users(@event.SenderId, @event.RecipientId);
        await clients.MessageProcessed(
            new MessageProcessedNotification(@event.MessageId, @event.ConversationId, @event.Status, @event.Reason));

        logger.LogInformation(
            "Notified {Status} for message {MessageId} from {CloudEventType} {CloudEventId}",
            @event.Status,
            @event.MessageId,
            MessageProcessedEvent.CloudEventType,
            cloudEvent.Id);
    }
}

public static class MessageProcessedValidation
{
    public static async Task<MessageProcessedEvent> ValidatedDataAsync(
        this IValidator<MessageProcessedEvent> validator,
        CloudEvent<MessageProcessedEvent> cloudEvent,
        CancellationToken ct)
    {
        if (cloudEvent.Type != MessageProcessedEvent.CloudEventType)
            throw new ValidationException(
                $"CloudEvent {cloudEvent.Id} has type '{cloudEvent.Type}', expected '{MessageProcessedEvent.CloudEventType}'.");

        var @event = cloudEvent.Data
                     ?? throw new ValidationException($"CloudEvent {cloudEvent.Id} has no data.");
        await validator.ValidateAndThrowAsync(@event, ct);
        return @event;
    }
}
