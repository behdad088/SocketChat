using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Calls;

[Collection(ChatApiCollection.Name)]
public class CallEntryPublisherTests(ChatApiFixture fixture)
{
    private const string CreatedExchange = "chat.message.created";

    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);

    private IPendingMessageCache Cache => fixture.Factory.Services.GetRequiredService<IPendingMessageCache>();

    private CallEntryPublisher Publisher => fixture.Factory.Services.GetRequiredService<CallEntryPublisher>();

    [Fact]
    public async Task Publish_SendsMessageReceivedToBothSides()
    {
        await using var chat = await fixture.ChatAsync();
        var callerReceived = chat.SenderConnection.Receive<ChatMessageNotification>(nameof(IChatClient.MessageReceived));
        var calleeReceived = chat.RecipientConnection.Receive<ChatMessageNotification>(nameof(IChatClient.MessageReceived));
        var entry = Entry(chat, "completed", 252);

        await Publisher.PublishAsync(entry, CancellationToken.None);

        foreach (var received in new[] { callerReceived, calleeReceived })
        {
            var notification = await received.WaitAsync(ReceiveTimeout);
            notification.Id.ShouldBe(entry.MessageId);
            notification.SenderId.ShouldBe(chat.Sender);
            notification.Content.ShouldBe("");
            notification.Kind.ShouldBe("call");
            notification.Call.ShouldBe(new CallNotification(entry.CallId, "completed", 252));
        }
    }

    [Fact]
    public async Task Publish_PublishesMessageCreatedWithTheCall()
    {
        await using var chat = await fixture.ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        var entry = Entry(chat, "missed", null);

        await Publisher.PublishAsync(entry, CancellationToken.None);

        using var json = await fixture.Broker.ReadJsonAsync(queue);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(entry.MessageId);
        data.GetProperty("sender_id").GetString().ShouldBe(chat.Sender);
        data.GetProperty("recipient_id").GetString().ShouldBe(chat.Recipient);
        data.GetProperty("content").GetString().ShouldBe("");
        data.GetProperty("kind").GetString().ShouldBe("call");
        data.GetProperty("call").GetProperty("call_id").GetString().ShouldBe(entry.CallId);
        data.GetProperty("call").GetProperty("outcome").GetString().ShouldBe("missed");
        data.GetProperty("call").GetProperty("duration_seconds").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Publish_IsPendingForSync()
    {
        await using var chat = await fixture.ChatAsync();
        var entry = Entry(chat, "declined", null);

        await Publisher.PublishAsync(entry, CancellationToken.None);

        (await Cache.IsPendingAsync(chat.ConversationId, entry.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Publish_Twice_PublishesTheSameMessageId()
    {
        await using var chat = await fixture.ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        var entry = Entry(chat, "declined", null);

        await Publisher.PublishAsync(entry, CancellationToken.None);
        await Publisher.PublishAsync(entry, CancellationToken.None);

        foreach (var _ in new[] { 1, 2 })
        {
            using var json = await fixture.Broker.ReadJsonAsync(queue);
            json.ShouldNotBeNull().RootElement.GetProperty("data").GetProperty("message_id").GetString()
                .ShouldBe(entry.MessageId);
        }
    }

    [Fact]
    public async Task Publish_WhenThePendingCacheIsDown_Throws()
    {
        await using var chat = await fixture.ChatAsync();
        fixture.Faults.FailPendingCache(chat.ConversationId);
        try
        {
            await Should.ThrowAsync<PendingCacheUnavailableException>(
                () => Publisher.PublishAsync(Entry(chat, "missed", null), CancellationToken.None));
        }
        finally
        {
            fixture.Faults.Clear(chat.ConversationId);
        }
    }

    private static CallEntry Entry(HubChat chat, string outcome, int? durationSeconds)
    {
        var now = DateTimeOffset.UtcNow;
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        return new CallEntry(
            Ulid.NewUlid(createdAt).ToString(), chat.ConversationId, chat.Sender, chat.Recipient,
            Ulid.NewUlid().ToString(), outcome, durationSeconds, createdAt);
    }
}
