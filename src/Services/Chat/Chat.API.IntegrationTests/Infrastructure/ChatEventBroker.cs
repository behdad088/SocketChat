using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Chat.API.IntegrationTests.Infrastructure;

// Publishes and reads CloudEvents the way the other SocketChat services do: raw JSON on durable fanout
// exchanges.
public sealed class ChatEventBroker : IAsyncDisposable
{
    // MassTransit adds this header to a dead-lettered message only when the message was retried first.
    public const string RetryCountHeader = "MT-Fault-RetryCount";

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ErrorQueueTimeout = TimeSpan.FromSeconds(30);

    private readonly IConnection _connection;
    private readonly IChannel _channel;

    private ChatEventBroker(IConnection connection, IChannel channel)
    {
        _connection = connection;
        _channel = channel;
    }

    public static async Task<ChatEventBroker> CreateAsync(string amqpUri)
    {
        var connection = await new ConnectionFactory { Uri = new Uri(amqpUri) }.CreateConnectionAsync();
        var channel = await connection.CreateChannelAsync();
        return new ChatEventBroker(connection, channel);
    }

    public async Task<Guid> PublishAsync(string exchange, string type, object? data)
    {
        var id = Guid.NewGuid();
        var cloudEvent = new Dictionary<string, object?>
        {
            ["id"] = id.ToString(),
            ["type"] = type,
            ["source"] = "urn:socketchat:chat-api",
            ["specversion"] = "1.0",
            ["datacontenttype"] = "application/json",
            ["time"] = DateTimeOffset.UtcNow,
            ["data"] = data
        };

        await PublishBodyAsync(exchange, id, JsonSerializer.SerializeToUtf8Bytes(cloudEvent));
        return id;
    }

    public async Task<Guid> PublishBodyAsync(string exchange, string body)
    {
        var id = Guid.NewGuid();
        await PublishBodyAsync(exchange, id, Encoding.UTF8.GetBytes(body));
        return id;
    }

    public async Task<string> BindQueueAsync(string exchange)
    {
        await _channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false);
        var queue = await _channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true);
        await _channel.QueueBindAsync(queue.QueueName, exchange, routingKey: string.Empty);
        return queue.QueueName;
    }

    public Task<uint> CountMessagesAsync(string queue) => _channel.MessageCountAsync(queue);

    // Returns the body of the next message on the queue, or null when none arrives within 10 s.
    public async Task<JsonDocument?> ReadJsonAsync(string queue)
    {
        var deadline = DateTime.UtcNow + ReadTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await _channel.BasicGetAsync(queue, autoAck: true) is { } message)
                return JsonDocument.Parse(message.Body);
            await Task.Delay(50);
        }

        return null;
    }

    // A message MassTransit dead-letters keeps its body and AMQP message id in `<queue>_error`. Returns its
    // headers, or null when it doesn't arrive within 30 s.
    public async Task<IDictionary<string, object?>?> WaitForErrorQueueAsync(string queue, Guid messageId)
    {
        var deadline = DateTime.UtcNow + ErrorQueueTimeout;
        while (DateTime.UtcNow < deadline)
        {
            // BasicGet on a queue that doesn't exist yet closes the channel, so each attempt uses its own.
            await using var channel = await _connection.CreateChannelAsync();
            try
            {
                while (await channel.BasicGetAsync($"{queue}_error", autoAck: true) is { } message)
                {
                    if (message.BasicProperties.MessageId == messageId.ToString())
                        return message.BasicProperties.Headers ?? new Dictionary<string, object?>();
                }
            }
            catch (OperationInterruptedException)
            {
            }

            await Task.Delay(100);
        }

        return null;
    }

    // RabbitMQ accepts redeclaring an existing queue only when its arguments match, so the declaration succeeds
    // only if the queue has this TTL; a mismatch fails with 406 PRECONDITION_FAILED and closes the channel.
    // Declaring a queue that doesn't exist creates it.
    public async Task<bool> HasMessageTtlAsync(string queue, TimeSpan ttl)
    {
        await using var channel = await _connection.CreateChannelAsync();
        try
        {
            await channel.QueueDeclareAsync(
                queue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-message-ttl"] = (int)ttl.TotalMilliseconds });
            return true;
        }
        catch (OperationInterruptedException)
        {
            return false;
        }
    }

    private async Task PublishBodyAsync(string exchange, Guid id, byte[] body)
    {
        await _channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false);
        await _channel.BasicPublishAsync(
            exchange,
            routingKey: string.Empty,
            mandatory: false,
            basicProperties: new BasicProperties { ContentType = "application/json", MessageId = id.ToString() },
            body: body);
    }

    public async ValueTask DisposeAsync()
    {
        await _channel.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
