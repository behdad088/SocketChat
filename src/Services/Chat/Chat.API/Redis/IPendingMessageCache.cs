using Chat.Messaging;

namespace Chat.Api.Redis;

public interface IPendingMessageCache
{
    Task AddAsync(MessageCreatedEvent message);

    Task RemoveAsync(string conversationId, string messageId);

    Task<IReadOnlyList<MessageCreatedEvent>> ListAsync(string conversationId);

    Task<bool> IsPendingAsync(string conversationId, string messageId);

    Task<MessageCreatedEvent> ReserveCorrelationAsync(
        string senderId, string correlationId, MessageCreatedEvent candidate);
}
