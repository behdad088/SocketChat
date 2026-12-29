namespace Chat.Messaging;

public interface IChatEventPublisher
{
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct) where TEvent : class, IChatEvent;
}
