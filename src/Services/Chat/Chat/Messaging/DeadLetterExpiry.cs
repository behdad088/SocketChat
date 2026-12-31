using MassTransit;

namespace Chat.Messaging;

public static class DeadLetterExpiry
{
    // RabbitMQ refuses to redeclare a queue with different arguments, so a changed TTL needs the existing
    // _error and _skipped queues deleted first.
    public static readonly TimeSpan Ttl = TimeSpan.FromDays(7);

    public static void ExpireDeadLetters(this IRabbitMqBusFactoryConfigurator cfg)
    {
        cfg.SendTopology.ConfigureErrorSettings = settings =>
            settings.SetQueueArgument("x-message-ttl", (int)Ttl.TotalMilliseconds);
        cfg.SendTopology.ConfigureDeadLetterSettings = settings =>
            settings.SetQueueArgument("x-message-ttl", (int)Ttl.TotalMilliseconds);
    }
}
