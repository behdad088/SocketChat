namespace Chat.Messaging;

public interface IChatEvent
{
    static abstract string CloudEventType { get; }
    static abstract string ExchangeName { get; }
}
