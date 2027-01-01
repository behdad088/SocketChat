using System.Collections.Concurrent;

namespace Chat.EventProcessor.IntegrationTests.Ordering;

[Collection(OrderingLabCollection.Name)]
public class DeliveryOrderTests(OrderingLabFixture lab)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Fixture_EnablesTheConsistentHashPlugin()
    {
        (await lab.ListEnabledPluginsAsync()).ShouldContain("rabbitmq_consistent_hash_exchange");
    }

    [Fact]
    public async Task OneQueue_OneConsumer_DeliversInPublishOrder()
    {
        await using var connection = await lab.ConnectAsync();
        await using var publisher = await connection.CreateChannelAsync();
        var queue = Lab.Name("fifo");
        await publisher.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        for (var sequence = 1; sequence <= 20; sequence++)
            await Lab.PublishAsync(publisher, string.Empty, queue, "conversation", sequence);
        var handled = new ConcurrentQueue<int>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var consumer = await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
        {
            handled.Enqueue(message.Sequence);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
            if (handled.Count == 20)
                done.TrySetResult();
        });

        await done.Task.WaitAsync(Timeout);
        handled.ToArray().ShouldBe(Enumerable.Range(1, 20));
    }

    [Fact]
    public async Task CompetingConsumers_CanFinishANewerMessageFirst()
    {
        using var deadline = new CancellationTokenSource(Timeout);
        await using var connection = await lab.ConnectAsync();
        var (queue, handled, done, handle) = await GatedQueueAsync(connection, deadline.Token);

        await using var first = await Lab.ConsumeAsync(connection, queue, prefetch: 1, handle);
        await using var second = await Lab.ConsumeAsync(connection, queue, prefetch: 1, handle);
        await PublishOneAndTwoAsync(connection, queue);

        await done.Task.WaitAsync(deadline.Token);
        handled.ToArray().ShouldBe([2, 1]);
    }

    [Fact]
    public async Task PrefetchAboveOne_WithConcurrentHandling_CanFinishANewerMessageFirst()
    {
        using var deadline = new CancellationTokenSource(Timeout);
        await using var connection = await lab.ConnectAsync(dispatchConcurrency: 2);
        var (queue, handled, done, handle) = await GatedQueueAsync(connection, deadline.Token);

        await using var consumer = await Lab.ConsumeAsync(connection, queue, prefetch: 10, handle);
        await PublishOneAndTwoAsync(connection, queue);

        await done.Task.WaitAsync(deadline.Token);
        handled.ToArray().ShouldBe([2, 1]);
    }

    // Message 1 is held until message 2 has finished, or until the test's deadline so a failing test doesn't wait
    // twice. Prefetch 1 keeps message 2 away from whichever consumer holds message 1, and a dispatch concurrency of 2
    // lets one consumer handle both at once.
    private static async Task<(string Queue, ConcurrentQueue<int> Handled, TaskCompletionSource Done, Lab.Handler Handle)>
        GatedQueueAsync(RabbitMQ.Client.IConnection connection, CancellationToken deadline)
    {
        await using var channel = await connection.CreateChannelAsync();
        var queue = Lab.Name("gated");
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        var handled = new ConcurrentQueue<int>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Lab.Handler handle = async (message, delivery, consumerChannel) =>
        {
            if (message.Sequence == 1)
                await secondFinished.Task.WaitAsync(deadline);
            handled.Enqueue(message.Sequence);
            await consumerChannel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
            if (message.Sequence == 2)
                secondFinished.TrySetResult();
            if (handled.Count == 2)
                done.TrySetResult();
        };
        return (queue, handled, done, handle);
    }

    private static async Task PublishOneAndTwoAsync(RabbitMQ.Client.IConnection connection, string queue)
    {
        await using var publisher = await connection.CreateChannelAsync();
        await Lab.PublishAsync(publisher, string.Empty, queue, "conversation", 1);
        await Lab.PublishAsync(publisher, string.Empty, queue, "conversation", 2);
    }
}
