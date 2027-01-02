using System.Collections.Concurrent;
using RabbitMQ.Client;

namespace Chat.EventProcessor.IntegrationTests.Ordering;

[Collection(OrderingLabCollection.Name)]
public class PartitionedOrderTests(OrderingLabFixture lab)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, object?> SingleActiveConsumer = new()
    {
        ["x-single-active-consumer"] = true
    };

    [Fact]
    public async Task SingleActiveConsumer_GivesEveryMessageToOneConsumer_UntilItLeaves()
    {
        await using var connection = await lab.ConnectAsync();
        await using var publisher = await connection.CreateChannelAsync();
        var queue = Lab.Name("single-active");
        await publisher.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, SingleActiveConsumer);
        var aHandled = new ConcurrentQueue<int>();
        var bHandled = new ConcurrentQueue<int>();
        var aHolding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A acks 1 to 3 and leaves 4 unacked; prefetch 1 then keeps 5 and 6 in the queue.
        await using var a = await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
        {
            if (message.Sequence == 4)
            {
                aHolding.TrySetResult();
                return;
            }

            aHandled.Enqueue(message.Sequence);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        });
        await using var b = await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
        {
            bHandled.Enqueue(message.Sequence);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
            if (bHandled.Count == 3)
                bDone.TrySetResult();
        });

        for (var sequence = 1; sequence <= 6; sequence++)
            await Lab.PublishAsync(publisher, string.Empty, queue, "conversation", sequence);
        await aHolding.Task.WaitAsync(Timeout);
        await a.DisposeAsync();
        await bDone.Task.WaitAsync(Timeout);

        aHandled.ToArray().ShouldBe([1, 2, 3]);
        bHandled.ToArray().ShouldBe([4, 5, 6]);
    }

    [Fact]
    public async Task ConsistentHash_WithASingleActiveConsumerPerQueue_KeepsEachConversationInOrder()
    {
        await using var connection = await lab.ConnectAsync();
        await using var publisher = await connection.CreateChannelAsync();
        var exchange = Lab.Name("by-conversation");
        await publisher.ExchangeDeclareAsync(exchange, "x-consistent-hash", durable: true, autoDelete: false);
        string[] queues = [Lab.Name("partition-1"), Lab.Name("partition-2")];
        var records = new ConcurrentQueue<(string Queue, string Consumer, string Conversation, int Sequence)>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumers = new List<IChannel>();
        foreach (var queue in queues)
        {
            await publisher.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, SingleActiveConsumer);
            // In a consistent-hash binding the routing key is the queue's weight, not a pattern.
            await publisher.QueueBindAsync(queue, exchange, routingKey: "1");
            for (var i = 0; i < 2; i++)
            {
                var consumer = $"{queue}/{i}";
                consumers.Add(await Lab.ConsumeAsync(connection, queue, prefetch: 1, async (message, delivery, channel) =>
                {
                    records.Enqueue((queue, consumer, message.Conversation, message.Sequence));
                    await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
                    if (records.Count == 100)
                        done.TrySetResult();
                }));
            }
        }

        try
        {
            // Fixed ids hash the same on every run, so the split across the two queues is always the same.
            var conversations = Enumerable.Range(1, 20).Select(n => $"conversation-{n:D2}").ToArray();
            for (var sequence = 1; sequence <= 5; sequence++)
                foreach (var conversation in conversations)
                    await Lab.PublishAsync(publisher, exchange, conversation, conversation, sequence);
            await done.Task.WaitAsync(Timeout);

            var handled = records.ToArray();
            foreach (var conversation in conversations)
            {
                var its = handled.Where(record => record.Conversation == conversation).ToArray();
                its.Select(record => record.Queue).Distinct().Count().ShouldBe(1);
                its.Select(record => record.Sequence).ShouldBe([1, 2, 3, 4, 5]);
            }

            handled.Select(record => record.Queue).Distinct().Count().ShouldBe(2);
            // Each queue has two consumers, and single active consumer lets only one of them take messages.
            foreach (var queue in queues)
                handled.Where(record => record.Queue == queue).Select(record => record.Consumer).Distinct().Count()
                    .ShouldBe(1);
        }
        finally
        {
            foreach (var consumer in consumers)
                await consumer.DisposeAsync();
        }
    }
}
