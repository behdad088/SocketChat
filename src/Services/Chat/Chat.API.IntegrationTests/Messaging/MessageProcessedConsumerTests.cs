using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Chat.Messaging;
using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Messaging;

[Collection(ChatApiCollection.Name)]
public class MessageProcessedConsumerTests(ChatApiFixture fixture)
{
    private const string Exchange = "chat.message.processed";
    private const string Queue = "chat.api.message.processed";
    private const string ProcessedType = "com.socketchat.chat.message.processed";

    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<string, (string Type, Func<string, object?> Data)> InvalidEvents = new()
    {
        ["wrong type"] = ("com.socketchat.chat.message.created", sender => Event(sender)),
        ["no data"] = (ProcessedType, _ => null),
        ["unknown status"] = (ProcessedType, sender => Event(sender, status: "unknown")),
        ["rejected without a reason"] = (ProcessedType, sender => Event(sender, recipient: null, status: "rejected")),
        ["persisted without a recipient"] = (ProcessedType, sender => Event(sender, recipient: null)),
        ["persisted with a reason"] = (ProcessedType, sender => Event(sender, reason: "not_found")),
        ["rejected with an unknown reason"] =
            (ProcessedType, sender => Event(sender, recipient: null, status: "rejected", reason: "unknown")),
        ["empty message id"] = (ProcessedType, sender => Event(sender, messageId: ""))
    };

    public static IEnumerable<object[]> InvalidEventNames => InvalidEvents.Keys.Select(name => new object[] { name });

    [Fact]
    public async Task Persisted_ReachesTheSenderAndTheRecipient()
    {
        // Arrange
        var (sender, recipient, bystander) = (NewUserId(), NewUserId(), NewUserId());
        await using var senderConnection = await ConnectAsync(sender);
        await using var recipientConnection = await ConnectAsync(recipient);
        await using var bystanderConnection = await ConnectAsync(bystander);
        var senderReceived = Receive(senderConnection);
        var recipientReceived = Receive(recipientConnection);
        var bystanderReceived = Receive(bystanderConnection);
        var messageId = Ulid.NewUlid().ToString();
        var conversationId = Ulid.NewUlid().ToString();

        // Act
        await fixture.Broker.PublishAsync(Exchange, ProcessedType,
            Event(sender, recipient, messageId: messageId, conversationId: conversationId));

        // Assert
        var expected = new MessageProcessedNotification(messageId, conversationId, "persisted", null);
        (await senderReceived.WaitAsync(ReceiveTimeout)).ShouldBe(expected);
        (await recipientReceived.WaitAsync(ReceiveTimeout)).ShouldBe(expected);
        await Task.Delay(SilenceWindow);
        bystanderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Rejected_WithoutARecipient_ReachesOnlyTheSender()
    {
        // Arrange
        var (sender, otherUser) = (NewUserId(), NewUserId());
        await using var senderConnection = await ConnectAsync(sender);
        await using var otherConnection = await ConnectAsync(otherUser);
        var senderReceived = Receive(senderConnection);
        var otherReceived = Receive(otherConnection);
        var messageId = Ulid.NewUlid().ToString();
        var conversationId = Ulid.NewUlid().ToString();

        // Act
        await fixture.Broker.PublishAsync(Exchange, ProcessedType,
            Event(sender, recipient: null, status: "rejected", reason: "not_found", messageId: messageId,
                conversationId: conversationId));

        // Assert
        (await senderReceived.WaitAsync(ReceiveTimeout))
            .ShouldBe(new MessageProcessedNotification(messageId, conversationId, "rejected", "not_found"));
        await Task.Delay(SilenceWindow);
        otherReceived.IsCompleted.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(InvalidEventNames))]
    public async Task InvalidMessageProcessed_IsMovedToTheErrorQueueWithoutRetries(string invalidEvent)
    {
        // Arrange
        var (type, data) = InvalidEvents[invalidEvent];
        var sender = NewUserId();
        await using var senderConnection = await ConnectAsync(sender);
        var senderReceived = Receive(senderConnection);

        // Act
        var cloudEventId = await fixture.Broker.PublishAsync(Exchange, type, data(sender));

        // Assert
        var headers = await fixture.Broker.WaitForErrorQueueAsync(Queue, cloudEventId);
        headers.ShouldNotBeNull();
        headers.ShouldNotContainKey(ChatEventBroker.RetryCountHeader);
        senderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task MessageProcessed_ThatIsNotJson_IsMovedToTheErrorQueue()
    {
        var messageId = await fixture.Broker.PublishBodyAsync(Exchange, "not json");

        (await fixture.Broker.WaitForErrorQueueAsync(Queue, messageId)).ShouldNotBeNull();
    }

    private static string NewUserId() => $"test-user-{Guid.NewGuid()}";

    private static object Event(
        string sender,
        string? recipient = "test-user-recipient",
        string status = MessageProcessedStatus.Persisted,
        string? reason = null,
        string? messageId = null,
        string? conversationId = null) => new
    {
        message_id = messageId ?? Ulid.NewUlid().ToString(),
        conversation_id = conversationId ?? Ulid.NewUlid().ToString(),
        sender_id = sender,
        recipient_id = recipient,
        status,
        reason,
        processed_at = DateTimeOffset.UtcNow
    };

    private async Task<HubConnection> ConnectAsync(string userId)
    {
        var connection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(userId));
        await fixture.WaitForUserSubscribersAsync(userId, hosts: 1);
        return connection;
    }

    private static Task<MessageProcessedNotification> Receive(HubConnection connection)
    {
        var received = new TaskCompletionSource<MessageProcessedNotification>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<MessageProcessedNotification>(
            nameof(IChatClient.MessageProcessed), notification => received.TrySetResult(notification));
        return received.Task;
    }
}
