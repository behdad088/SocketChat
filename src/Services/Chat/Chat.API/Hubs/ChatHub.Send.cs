using Chat.Api.Authentication;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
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
        var conversation = await session.LoadAsync<ConversationDocument>(request.ConversationId, ct);
        if (conversation is null || !conversation.Participants.Contains(senderId))
            throw HubErrors.Of(HubErrors.NotFound);

        var recipientId = conversation.Participants.Single(participant => participant != senderId);
        if (await session.LoadAsync<ProfileDocument>(recipientId, ct) is { IsDeleted: true })
            throw HubErrors.Of(HubErrors.NotAllowed);

        var now = timeProvider.GetUtcNow();
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        var candidate = new MessageCreatedEvent(
            Ulid.NewUlid(createdAt).ToString(), request.ConversationId, senderId, recipientId, request.Content,
            request.RepliedTo, createdAt);

        MessageCreatedEvent message;
        try
        {
            message = await pendingCache.ReserveCorrelationAsync(senderId, request.CorrelationId, candidate);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not reserve correlation id for {ConversationId}", request.ConversationId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        if (message.ConversationId != request.ConversationId)
            throw HubErrors.Of(HubErrors.Invalid);

        // A resend of a message that is already saved must not push its original text again: it may have been
        // edited or deleted since.
        if (message.MessageId != candidate.MessageId &&
            await session.LoadAsync<MessageDocument>(message.MessageId, ct) is not null)
            return new SendMessageResult(message.MessageId, message.CreatedAt);

        try
        {
            await pendingCache.AddAsync(message);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not add pending message {MessageId}", message.MessageId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        try
        {
            await publisher.PublishAsync(message, ct);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not publish message {MessageId}", message.MessageId);
            await TryRemovePendingAsync(message);
            throw HubErrors.Of(HubErrors.Unavailable);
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

    private async Task TryRemovePendingAsync(MessageCreatedEvent message)
    {
        try
        {
            await pendingCache.RemoveAsync(message.ConversationId, message.MessageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not remove pending message {MessageId}", message.MessageId);
        }
    }
}
