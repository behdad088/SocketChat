using Chat.Api.Redis;
using Chat.Messaging;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class FaultyPendingMessageCache(IPendingMessageCache inner, ChatFaults faults) : IPendingMessageCache
{
    public async Task AddAsync(MessageCreatedEvent message)
    {
        ThrowIfFailing(message.ConversationId);
        await inner.AddAsync(message);
        if (faults.AddFailsAfterApplying(message.ConversationId))
            throw new PendingCacheUnavailableException(new InvalidOperationException("test"));
    }

    public Task RemoveAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        return inner.RemoveAsync(conversationId, messageId);
    }

    public Task PublishSucceededAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        return inner.PublishSucceededAsync(conversationId, messageId);
    }

    public Task PublishFailedAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        return inner.PublishFailedAsync(conversationId, messageId);
    }

    public async Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId)
    {
        ThrowIfFailing(conversationId);
        var pending = await inner.ListAsync(conversationId);
        await faults.RunAfterPendingListAsync(conversationId);
        return pending;
    }

    public async Task<bool> IsPendingAsync(string conversationId, string messageId)
    {
        ThrowIfFailing(conversationId);
        await faults.RunBeforeIsPendingAsync(conversationId);
        return await inner.IsPendingAsync(conversationId, messageId);
    }

    public async Task<MessageCreatedEvent?> FindCorrelationAsync(string senderId, string correlationId)
    {
        if (faults.CorrelationLookupFails(correlationId))
            throw new PendingCacheUnavailableException(new InvalidOperationException("test"));

        var reserved = await inner.FindCorrelationAsync(senderId, correlationId);
        await faults.RunAfterCorrelationLookupAsync(correlationId);
        return reserved;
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
