using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Chat.Api.Push;
using Chat.Messaging;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Chat.API.IntegrationTests.Messaging;

[Collection(ChatApiCollection.Name)]
public class PushNotificationTests(ChatApiFixture fixture)
{
    private const string Exchange = "chat.message.processed";
    private const string ProcessedType = "com.socketchat.chat.message.processed";

    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Persisted_SendsTheMessageToEachSubscription()
    {
        var chat = await ChatAsync(content: "test");
        var first = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        var second = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);

        await PublishAsync(chat);

        foreach (var endpoint in new[] { first, second })
        {
            var push = await fixture.Push.WaitForAsync(endpoint);
            using var payload = JsonDocument.Parse(push.Payload);
            payload.RootElement.GetProperty("type").GetString().ShouldBe("message");
            payload.RootElement.GetProperty("conversation_id").GetString().ShouldBe(chat.ConversationId);
            payload.RootElement.GetProperty("message_id").GetString().ShouldBe(chat.MessageId);
            payload.RootElement.GetProperty("sender_id").GetString().ShouldBe(chat.Sender);
            payload.RootElement.GetProperty("sender_name").GetString().ShouldBe("Test Sender");
            payload.RootElement.GetProperty("preview").GetString().ShouldBe("test");
            push.Options.ShouldBe(new PushMessageOptions(TimeSpan.FromDays(1), "high", chat.ConversationId));
        }
    }

    [Fact]
    public async Task Persisted_ToAMutedChat_SendsNothing()
    {
        var chat = await ChatAsync();
        await fixture.Seed.SetPreferencesAsync(chat.Recipient, chat.Sender, ChannelState.Muted, isPinned: null);
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);

        await PublishAndWaitAsync(chat);

        await Task.Delay(SilenceWindow);
        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    [Fact]
    public async Task Persisted_WhileTheRecipientIsOnline_SendsNothing()
    {
        var chat = await ChatAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        await using var recipientConnection = await fixture.ConnectUserAsync(chat.Recipient);

        await PublishAndWaitAsync(chat);

        await Task.Delay(SilenceWindow);
        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    [Fact]
    public async Task Persisted_WhenPresenceFails_StillSends()
    {
        var chat = await ChatAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        fixture.Faults.FailPresence(chat.Recipient);

        await PublishAsync(chat);

        await fixture.Push.WaitForAsync(endpoint);
    }

    [Theory]
    [InlineData(MessageProcessedStatus.Rejected, "not_allowed")]
    [InlineData(MessageProcessedStatus.Failed, null)]
    public async Task Rejected_And_Failed_SendNothing(string status, string? reason)
    {
        var chat = await ChatAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);

        await PublishAndWaitAsync(chat, status, reason);

        await Task.Delay(SilenceWindow);
        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    [Fact]
    public async Task Persisted_WithOneGoneSubscription_StillSendsToTheOthers()
    {
        var chat = await ChatAsync();
        var gone = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        var live = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        fixture.Push.Respond(gone, PushSendResult.Gone);

        await PublishAsync(chat);

        await fixture.Push.WaitForAsync(gone);
        await fixture.Push.WaitForAsync(live);
        await WaitUntilAsync(async () => await LoadSubscriptionAsync(gone) is null);
        (await LoadSubscriptionAsync(live)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Persisted_WhenTheSenderThrows_StillCompletesTheConsumer()
    {
        var chat = await ChatAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        fixture.Push.Throw(endpoint);
        await using var senderConnection = await fixture.ConnectUserAsync(chat.Sender);
        var processed = new List<MessageProcessedNotification>();
        senderConnection.On<MessageProcessedNotification>(nameof(IChatClient.MessageProcessed), notification =>
        {
            lock (processed)
                processed.Add(notification);
        });

        await PublishAsync(chat);

        await fixture.Push.WaitForAsync(endpoint);
        await Task.Delay(SilenceWindow);
        fixture.Push.SentTo(endpoint).Count.ShouldBe(1);
        lock (processed)
            processed.ShouldHaveSingleItem().MessageId.ShouldBe(chat.MessageId);
    }

    [Fact]
    public async Task Persisted_WithAPreviewOver100Characters_IsCut()
    {
        var content = new string('a', 100) + new string('b', 50);
        var chat = await ChatAsync(content);
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);

        await PublishAsync(chat);

        var push = await fixture.Push.WaitForAsync(endpoint);
        using var payload = JsonDocument.Parse(push.Payload);
        payload.RootElement.GetProperty("preview").GetString().ShouldBe(new string('a', 100));
    }

    [Fact]
    public async Task Persisted_WhenPushIsNotConfigured_SendsNothing()
    {
        var chat = await ChatAsync();
        var endpoint = await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        var notifier = ActivatorUtilities.CreateInstance<MessageNotifier>(
            fixture.Factory.Services, Options.Create(new WebPushOptions()));

        await notifier.NotifyAsync(Event(chat), CancellationToken.None);

        fixture.Push.SentTo(endpoint).ShouldBeEmpty();
    }

    [Fact]
    public async Task Persisted_WhenBuildingTheNotificationFails_DoesNotThrow()
    {
        var chat = await ChatAsync();
        await fixture.Seed.PushSubscriptionAsync(chat.Recipient);
        GetProfiles failingProfiles = (_, _, _) => throw new InvalidOperationException("test");
        var notifier = ActivatorUtilities.CreateInstance<MessageNotifier>(fixture.Factory.Services, failingProfiles);

        await Should.NotThrowAsync(() => notifier.NotifyAsync(Event(chat), CancellationToken.None));
    }

    [Fact]
    public void PushClient_GivesUpAfterTenSeconds()
    {
        var factory = fixture.Factory.Services.GetRequiredService<IHttpClientFactory>();

        factory.CreateClient(nameof(IWebPushSender)).Timeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    private sealed record Chat(string Sender, string Recipient, string ConversationId, string MessageId);

    private async Task<Chat> ChatAsync(string content = "test")
    {
        var sender = await fixture.Seed.ProfileAsync("Test", "Sender");
        var recipient = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(sender, recipient);
        var messageId = await fixture.Seed.MessageAsync(conversationId, sender, content);
        return new Chat(sender, recipient, conversationId, messageId);
    }

    private static MessageProcessedEvent Event(
        Chat chat, string status = MessageProcessedStatus.Persisted, string? reason = null) =>
        new(chat.MessageId, chat.ConversationId, chat.Sender, chat.Recipient, status, reason, DateTimeOffset.UtcNow);

    private Task PublishAsync(Chat chat, string status = MessageProcessedStatus.Persisted, string? reason = null) =>
        fixture.Broker.PublishAsync(Exchange, ProcessedType, Event(chat, status, reason));

    // Push is sent after MessageProcessed reaches SignalR, so this marks the point the consumer has got to.
    private async Task PublishAndWaitAsync(
        Chat chat, string status = MessageProcessedStatus.Persisted, string? reason = null)
    {
        await using var senderConnection = await fixture.ConnectUserAsync(chat.Sender);
        var processed = senderConnection.Receive<MessageProcessedNotification>(nameof(IChatClient.MessageProcessed));
        await PublishAsync(chat, status, reason);
        await processed.WaitAsync(ReceiveTimeout);
    }

    private async Task<PushSubscriptionDocument?> LoadSubscriptionAsync(string endpoint)
    {
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        return await session.LoadAsync<PushSubscriptionDocument>(PushSubscriptionDocument.CreateId(endpoint));
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + ReceiveTimeout;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition was not met in time.");
            await Task.Delay(50);
        }
    }
}
