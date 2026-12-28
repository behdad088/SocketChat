using System.Collections.Concurrent;
using Chat.Messaging;

namespace Chat.EventProcessor.IntegrationTests.Infrastructure;

public sealed class PublishFaults
{
    private readonly ConcurrentDictionary<string, int> _persisted = new();

    public void FailPersistedTimes(string messageId, int times) => _persisted[messageId] = times;

    public IChatEventPublisher Wrap(IChatEventPublisher inner) => new FaultyPublisher(inner, this);

    private bool TakeFailure(string messageId)
    {
        if (!_persisted.TryGetValue(messageId, out var remaining) || remaining == 0)
            return false;

        _persisted[messageId] = remaining - 1;
        return true;
    }

    private sealed class FaultyPublisher(IChatEventPublisher inner, PublishFaults faults) : IChatEventPublisher
    {
        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent =>
            @event is MessageProcessedEvent { Status: MessageProcessedStatus.Persisted } processed
            && faults.TakeFailure(processed.MessageId)
                ? throw new InvalidOperationException("test")
                : inner.PublishAsync(@event, ct);
    }
}
