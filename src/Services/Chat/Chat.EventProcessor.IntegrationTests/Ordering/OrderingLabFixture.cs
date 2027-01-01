using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Testcontainers.RabbitMq;

namespace Chat.EventProcessor.IntegrationTests.Ordering;

// A broker of its own for the ordering lab, with the consistent-hash exchange plugin enabled. The plugin ships with
// RabbitMQ but is off by default.
public sealed class OrderingLabFixture : IAsyncLifetime
{
    private const ushort AmqpPort = 5672;
    private const string ConsistentHashPlugin = "rabbitmq_consistent_hash_exchange";

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder()
        .WithImage("rabbitmq:4-alpine")
        .WithUsername("rabbitmq")
        .WithPassword("rabbitmq")
        .Build();

    public async Task InitializeAsync()
    {
        await _rabbitMq.StartAsync();
        var result = await _rabbitMq.ExecAsync(["rabbitmq-plugins", "enable", ConsistentHashPlugin]);
        if (result.ExitCode != 0)
            throw new InvalidOperationException(
                $"Could not enable {ConsistentHashPlugin} (exit {result.ExitCode}): {result.Stdout}{result.Stderr}");
    }

    public Task DisposeAsync() => _rabbitMq.DisposeAsync().AsTask();

    public Task<IConnection> ConnectAsync(ushort dispatchConcurrency = 1) =>
        new ConnectionFactory
        {
            Uri = new Uri($"amqp://rabbitmq:rabbitmq@{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(AmqpPort)}"),
            ConsumerDispatchConcurrency = dispatchConcurrency
        }.CreateConnectionAsync();

    public async Task<string> ListEnabledPluginsAsync() =>
        (await _rabbitMq.ExecAsync(["rabbitmq-plugins", "list", "--enabled", "--minimal"])).Stdout;
}

// Runs after the other collections, so its container never competes with the pipeline tests' timeouts.
[CollectionDefinition(Name, DisableParallelization = true)]
public class OrderingLabCollection : ICollectionFixture<OrderingLabFixture>
{
    public const string Name = "OrderingLab";
}

public static class Lab
{
    public delegate Task Handler(LabMessage message, BasicDeliverEventArgs delivery, IChannel channel);

    public static string Name(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    public static ValueTask PublishAsync(
        IChannel channel, string exchange, string routingKey, string conversation, int sequence) =>
        channel.BasicPublishAsync(
            exchange,
            routingKey,
            mandatory: false,
            new BasicProperties { Persistent = true },
            JsonSerializer.SerializeToUtf8Bytes(new LabMessage(conversation, sequence)));

    public static LabMessage Read(ReadOnlyMemory<byte> body) => JsonSerializer.Deserialize<LabMessage>(body.Span)!;

    // The handler acks or nacks by itself. Dispose the returned channel to drop the consumer.
    public static async Task<IChannel> ConsumeAsync(IConnection connection, string queue, ushort prefetch, Handler handle)
    {
        var channel = await connection.CreateChannelAsync();
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: prefetch, global: false);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => handle(Read(delivery.Body), delivery, channel);
        await channel.BasicConsumeAsync(queue, autoAck: false, consumer);
        return channel;
    }
}

public sealed record LabMessage(string Conversation, int Sequence);
