using System.Collections.Concurrent;
using RabbitMQ.Client;

namespace Chat.EventProcessor.IntegrationTests.Ordering;

[Collection(OrderingLabCollection.Name)]
public class RetryOrderTests(OrderingLabFixture lab)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RequeuedMessage_GoesBackToTheHead_AndBlocksTheMessagesBehindIt()
    {
        await using var connection = await lab.ConnectAsync();
        var queue = Lab.Name("requeue");
        await PublishAsync(connection, queue, new Dictionary<string, object?>(), 3);
        var delivered = new ConcurrentQueue<int>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstDeliveries = 0;

        await using var consumer = await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
        {
            delivered.Enqueue(message.Sequence);
            if (message.Sequence == 1 && ++firstDeliveries <= 2)
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true);
            else
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
            if (message.Sequence == 3)
                done.TrySetResult();
        });

        await done.Task.WaitAsync(Timeout);
        // A classic queue puts a requeued message back at its original position: the head here.
        delivered.ToArray().ShouldBe([1, 1, 1, 2, 3]);
    }

    [Fact]
    public async Task DelayedRetry_PutsAFailedMessageBehindNewerOnes()
    {
        await using var connection = await lab.ConnectAsync();
        var queue = Lab.Name("main");
        var retryQueue = Lab.Name("retry");
        // A rejected message goes to the retry queue through the default exchange, waits out the TTL there, and is
        // dead-lettered back to the tail of the main queue.
        await using (var channel = await connection.CreateChannelAsync())
            await channel.QueueDeclareAsync(retryQueue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-message-ttl"] = 200,
                    ["x-dead-letter-exchange"] = string.Empty,
                    ["x-dead-letter-routing-key"] = queue
                });
        await PublishAsync(connection, queue, new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = string.Empty,
            ["x-dead-letter-routing-key"] = retryQueue
        }, 5);
        var delivered = new ConcurrentQueue<int>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = false;

        await using var consumer = await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
        {
            delivered.Enqueue(message.Sequence);
            if (message.Sequence == 1 && !failed)
            {
                failed = true;
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false);
                return;
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
            if (delivered.Count == 6)
                done.TrySetResult();
        });

        await done.Task.WaitAsync(Timeout);
        delivered.ToArray().ShouldBe([1, 2, 3, 4, 5, 1]);
    }

    private static async Task PublishAsync(
        IConnection connection, string queue, IDictionary<string, object?> arguments, int count)
    {
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments);
        for (var sequence = 1; sequence <= count; sequence++)
            await Lab.PublishAsync(channel, string.Empty, queue, "conversation", sequence);
    }
}
