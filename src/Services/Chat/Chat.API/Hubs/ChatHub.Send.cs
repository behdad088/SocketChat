using Chat.Api.Authentication;
using Chat.Api.RateLimiting;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
using Marten;
using Microsoft.AspNetCore.Authorization;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private static readonly SendMessageRequestValidator SendMessageValidator = new();

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task<SendMessageResult> SendMessage(SendMessageRequest request)
    {
        await ValidateAsync(SendMessageValidator, request);
        var ct = Context.ConnectionAborted;
        var senderId = CallerId;

        await using var session = store.QuerySession();
        var participants = await FindParticipantsAsync(session, request.ConversationId, ct);
        if (participants is null || !participants.Contains(senderId))
            throw HubErrors.Of(HubErrors.NotFound);

        var recipientId = participants.Single(participant => participant != senderId);
        if (await IsDeletedAsync(session, recipientId, ct))
            throw HubErrors.Of(HubErrors.NotAllowed);

        var reserved = await FindReservationAsync(senderId, request.CorrelationId);
        // A resend's reply was checked when its correlation id was reserved; the target may have left the cache since.
        if (reserved is null)
        {
            if (request.RepliedTo is not null)
            {
                switch (await FindMessageAsync(session, request.ConversationId, request.RepliedTo, ct))
                {
                    case MessageState.Missing:
                        throw HubErrors.Of(HubErrors.Invalid);
                    case MessageState.Call:
                        throw HubErrors.Of(HubErrors.NotAllowed);
                }
            }

            await TakeOrThrowAsync(RateLimitedAction.Send);
        }

        var (message, isNew) = reserved is null
            ? await ReserveAsync(request, senderId, recipientId)
            : (reserved, false);
        if (message.ConversationId != request.ConversationId)
            throw HubErrors.Of(HubErrors.Invalid);

        // A resend of a message that is already saved must not push its original text again: it may have been
        // edited or deleted since.
        if (!isNew && await IsSavedAsync(session, message.MessageId, ct))
            return new SendMessageResult(message.MessageId, message.CreatedAt);

        try
        {
            await pendingCache.AddAsync(message);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not add pending message {MessageId}", message.MessageId);
            // A timed-out reply does not mean the add did not reach Redis.
            await TryEndFailedAttemptAsync(message);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        try
        {
            // The message is pending by now, so the sender disconnecting must not cancel it.
            await publisher.PublishAsync(message, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not publish message {MessageId}", message.MessageId);
            await TryEndFailedAttemptAsync(message);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        // Attempts with the same correlation id share the message id: a failing one must not remove an entry that
        // another attempt published or is still publishing.
        try
        {
            await pendingCache.PublishSucceededAsync(message.ConversationId, message.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not mark message {MessageId} published", message.MessageId);
        }

        try
        {
            await Clients.Users([senderId, recipientId]).MessageReceived(ChatMessageNotification.From(message));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push MessageReceived for message {MessageId}", message.MessageId);
        }

        return new SendMessageResult(message.MessageId, message.CreatedAt);
    }

    // While Postgres is down the check is left to PersistMessage, which refuses a deleted recipient.
    private async Task<bool> IsDeletedAsync(IQuerySession session, string recipientId, CancellationToken ct)
    {
        if (_databaseDown)
            return false;

        try
        {
            return await session.LoadAsync<ProfileDocument>(recipientId, ct) is { IsDeleted: true };
        }
        catch (Exception exception) when (ConsumerRetryOptions.IsOutage(exception))
        {
            _databaseDown = true;
            logger.LogWarning(exception, "Could not check whether user {UserId} is deleted", recipientId);
            return false;
        }
    }

    // While Postgres is down the resend goes out again: the EventProcessor reports a message it already saved as
    // persisted without saving it twice.
    private async Task<bool> IsSavedAsync(IQuerySession session, string messageId, CancellationToken ct)
    {
        if (_databaseDown)
            return false;

        try
        {
            return await session.LoadAsync<MessageDocument>(messageId, ct) is not null;
        }
        catch (Exception exception) when (ConsumerRetryOptions.IsOutage(exception))
        {
            _databaseDown = true;
            logger.LogWarning(exception, "Could not check whether message {MessageId} is saved", messageId);
            return false;
        }
    }

    private async Task<MessageCreatedEvent?> FindReservationAsync(string senderId, string correlationId)
    {
        try
        {
            return await pendingCache.FindCorrelationAsync(senderId, correlationId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not look up correlation id {CorrelationId}", correlationId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }
    }

    private async Task<(MessageCreatedEvent Message, bool IsNew)> ReserveAsync(
        SendMessageRequest request, string senderId, string recipientId)
    {
        var now = timeProvider.GetUtcNow();
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        var candidate = new MessageCreatedEvent(
            Ulid.NewUlid(createdAt).ToString(), request.ConversationId, senderId, recipientId, request.Content,
            request.RepliedTo, createdAt);

        try
        {
            var message = await pendingCache.ReserveCorrelationAsync(senderId, request.CorrelationId, candidate);
            return (message, message.MessageId == candidate.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(
                exception, "Could not reserve correlation id for {ConversationId}", request.ConversationId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }
    }

    private async Task TryEndFailedAttemptAsync(MessageCreatedEvent message)
    {
        try
        {
            await pendingCache.PublishFailedAsync(message.ConversationId, message.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not remove pending message {MessageId}", message.MessageId);
        }
    }
}
