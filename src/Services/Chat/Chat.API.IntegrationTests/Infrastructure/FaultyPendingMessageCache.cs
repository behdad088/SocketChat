using Chat.Api.Redis;
using Chat.Messaging;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class FaultyPendingMessageCache(IPendingMessageCache inner, ChatFaults faults) : IPendingMessageCache
{
    public Task AddAsync(MessageCreatedEvent message)
    {
        ThrowIfFailing(message.ConversationId);
        return inner.AddAsync(message);
    }

    public Task RemoveAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        return inner.RemoveAsync(conversationId, messageId);
    }

    public Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId)
    {
        ThrowIfFailing(conversationId);
        return inner.ListAsync(conversationId);
    }

    public Task<bool> IsPendingAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        return inner.IsPendingAsync(conversationId, messageId);
    }

    public Task<MessageCreatedEvent> ReserveCorrelationAsync(
        string senderId, string correlationId, MessageCreatedEvent candidate)
    {
        ThrowIfFailing(candidate.ConversationId);
        return inner.ReserveCorrelationAsync(senderId, correlationId, candidate);
    }

    private void ThrowIfFailing(string conversationId)
    {
        if (faults.PendingCacheFails(conversationId))
            throw new PendingCacheUnavailableException(new InvalidOperationException("test"));
    }
}
