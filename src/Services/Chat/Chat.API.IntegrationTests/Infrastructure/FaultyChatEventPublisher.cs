using Chat.Messaging;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class FaultyChatEventPublisher(IChatEventPublisher inner, ChatFaults faults) : IChatEventPublisher
{
    public Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent =>
        @event is MessageCreatedEvent message && faults.PublishFails(message.ConversationId)
            ? throw new InvalidOperationException("test")
            : inner.PublishAsync(@event, ct);
}
