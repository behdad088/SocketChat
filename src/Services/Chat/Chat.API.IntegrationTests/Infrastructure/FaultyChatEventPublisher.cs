using Chat.Messaging;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class FaultyChatEventPublisher(IChatEventPublisher inner, ChatFaults faults) : IChatEventPublisher
{
    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent
    {
        if (@event is MessageCreatedEvent message)
        {
            if (faults.PublishFails(message.ConversationId))
                throw new InvalidOperationException("test");
            if (faults.PublishTimesOut(message.ConversationId))
                throw new OperationCanceledException("test");
            await faults.RunBeforePublishAsync(message.ConversationId, ct);
        }

        await inner.PublishAsync(@event, ct);
    }
}
