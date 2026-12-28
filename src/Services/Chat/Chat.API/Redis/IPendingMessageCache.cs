using Chat.Messaging;

namespace Chat.Api.Redis;

public interface IPendingMessageCache
{
    Task AddAsync(MessageCreatedEvent message);

    Task RemoveAsync(string conversationId, string messageId);

    Task PublishSucceededAsync(string conversationId, string messageId);

    Task PublishFailedAsync(string conversationId, string messageId);

    Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId);

    Task<bool> IsPendingAsync(string conversationId, string messageId);

    Task<MessageCreatedEvent?> FindCorrelationAsync(string senderId, string correlationId);

    Task<MessageCreatedEvent> ReserveCorrelationAsync(
        string senderId, string correlationId, MessageCreatedEvent candidate);
}
