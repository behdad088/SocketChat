using System.Text.Json;
using System.Text.Json.Serialization;
using Chat.EventProcessor.IntegrationTests.Infrastructure;
using Chat.EventProcessor.Messaging;
using Chat.Storage.Documents;
using static Chat.EventProcessor.IntegrationTests.Infrastructure.IdentityEventPublisher;

namespace Chat.EventProcessor.IntegrationTests.Messaging;

[Collection(EventProcessorCollection.Name)]
public class MessageCreatedEventsTests(EventProcessorFixture fixture)
{
    private const string CreatedExchange = "chat.message.created";
    private const string CreatedType = "com.socketchat.chat.message.created";
    private const string ProcessedExchange = "chat.message.processed";
    private const string Queue = "chat.eventprocessor.message.created";

    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<string, (string Type, Func<MessageData, object?> Data)> InvalidEvents = new()
    {
        ["wrong type"] = ("com.socketchat.chat.message.processed", message => message),
        ["no data"] = (CreatedType, _ => null),
        ["empty message id"] = (CreatedType, message => message with { MessageId = "" }),
        ["empty recipient id"] = (CreatedType, message => message with { RecipientId = "" }),
        ["empty content"] = (CreatedType, message => message with { Content = "" }),
        ["content with a NUL character"] = (CreatedType, message => message with { Content = "te\0st" }),
        ["call without details"] = (CreatedType, message => message with { Content = "", Kind = "call" }),
        ["text with call details"] = (CreatedType, message => message with { Call = CallData.Missed() }),
        ["call with content"] = (CreatedType, message => message.AsCall() with { Content = "test" }),
        ["call with an unknown outcome"] =
            (CreatedType, message => message.AsCall() with { Call = CallData.Missed() with { Outcome = "answered" } }),
        ["call with a negative duration"] =
            (CreatedType, message => message.AsCall() with
            {
                Call = CallData.Missed() with { Outcome = "completed", DurationSeconds = -1 }
            }),
        ["call with whitespace content"] = (CreatedType, message => message.AsCall() with { Content = " " }),
        ["missed call with a duration"] =
            (CreatedType, message => message.AsCall() with { Call = CallData.Missed() with { DurationSeconds = 5 } }),
        ["completed call without a duration"] =
            (CreatedType, message => message.AsCall() with { Call = CallData.Missed() with { Outcome = "completed" } }),
        ["call replying to a message"] =
            (CreatedType, message => message.AsCall() with { RepliedTo = Ulid.NewUlid().ToString() }),
        ["unknown kind"] = (CreatedType, message => message with { Kind = "video" })
    };

    public static IEnumerable<object[]> InvalidEventNames => InvalidEvents.Keys.Select(name => new object[] { name });

    [Fact]
    public async Task MessageCreated_IsSavedAndPublishesPersisted()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        using var json = await fixture.Identity.ReadJsonAsync(processed);
        json.ShouldNotBeNull();
        json.RootElement.GetProperty("type").GetString().ShouldBe("com.socketchat.chat.message.processed");
        json.RootElement.GetProperty("source").GetString().ShouldBe("urn:socketchat:chat-eventprocessor");
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(message.MessageId);
        data.GetProperty("conversation_id").GetString().ShouldBe(chat.ConversationId);
        data.GetProperty("sender_id").GetString().ShouldBe(chat.UserId);
        data.GetProperty("recipient_id").GetString().ShouldBe(chat.PeerId);
        data.GetProperty("status").GetString().ShouldBe("persisted");
        data.GetProperty("reason").ValueKind.ShouldBe(JsonValueKind.Null);
        var saved = await fixture.LoadMessageAsync(message.MessageId);
        saved.ShouldNotBeNull();
        saved.Content.ShouldBe("test");
        saved.CreatedAt.ShouldBe(message.CreatedAt);
    }

    [Fact]
    public async Task CallCreated_IsSavedWithItsCallAndPublishesPersisted()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId).AsCall();

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        var saved = (await fixture.LoadMessageAsync(message.MessageId)).ShouldNotBeNull();
        saved.Kind.ShouldBe(MessageKinds.Call);
        saved.Content.ShouldBe("");
        saved.Call.ShouldBe(new CallRecord { CallId = message.Call!.CallId, Outcome = "missed", DurationSeconds = null });
    }

    [Fact]
    public async Task CallCreated_CompletedWithZeroSeconds_IsSaved()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId).AsCall() with
        {
            Call = CallData.Missed() with { Outcome = "completed", DurationSeconds = 0 }
        };

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        (await fixture.LoadMessageAsync(message.MessageId)).ShouldNotBeNull().Call.ShouldNotBeNull()
            .DurationSeconds.ShouldBe(0);
    }

    [Fact]
    public async Task MessageCreated_Twice_PublishesPersistedBothTimes()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);
        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
    }

    [Fact]
    public async Task MessageCreated_ForAnUnknownConversation_PublishesRejectedNotFoundWithTheRecipient()
    {
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var recipientId = Guid.NewGuid().ToString();
        var message = MessageData.New(Ulid.NewUlid().ToString(), Guid.NewGuid().ToString(), recipientId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        using var json = await fixture.Identity.ReadJsonAsync(processed);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(message.MessageId);
        data.GetProperty("status").GetString().ShouldBe("rejected");
        data.GetProperty("reason").GetString().ShouldBe("not_found");
        data.GetProperty("recipient_id").GetString().ShouldBe(recipientId);
    }

    [Fact]
    public async Task MessageCreated_FromANonParticipant_PublishesRejectedNotAllowedWithTheRecipient()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, Guid.NewGuid().ToString(), chat.PeerId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        using var json = await fixture.Identity.ReadJsonAsync(processed);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("status").GetString().ShouldBe("rejected");
        data.GetProperty("reason").GetString().ShouldBe("not_allowed");
        data.GetProperty("recipient_id").GetString().ShouldBe(chat.PeerId);
        (await fixture.LoadMessageAsync(message.MessageId)).ShouldBeNull();
    }

    [Fact]
    public async Task MessageCreated_ToADeletedRecipient_PublishesRejectedNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        await fixture.StoreProfileAsync(new ProfileDocument
        {
            Id = chat.PeerId, Username = string.Empty, Email = string.Empty, IsDeleted = true, Version = 1
        });
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        using var json = await fixture.Identity.ReadJsonAsync(processed);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("status").GetString().ShouldBe("rejected");
        data.GetProperty("reason").GetString().ShouldBe("not_allowed");
        (await fixture.LoadMessageAsync(message.MessageId)).ShouldBeNull();
    }

    [Fact]
    public async Task MessageCreated_WhenTheFirstSaveConflicts_PublishesPersistedOnce()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        fixture.PersistFaults.ConflictOnce(message.MessageId);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_WhenTwoAttemptsFail_PublishesOnlyPersisted()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        fixture.PersistFaults.FailTimes(message.MessageId, 2);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_WhenOnlyTheLastAttemptSucceeds_PublishesOnlyPersisted()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        // The first delivery plus RetryLimit retries: failing RetryLimit times leaves only the last attempt.
        fixture.PersistFaults.FailTimes(message.MessageId, fixture.RetryLimit);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_WhenTheSaveFailsMoreThanTenTimes_StillPersists()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        fixture.PersistFaults.FailTimes(message.MessageId, 11);

        await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_SavedButPersistedNeverPublished_PublishesPersistedOnTheLastAttempt()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        // The first delivery plus RetryLimit retries each save and then fail to publish persisted.
        fixture.PublishFaults.FailPersistedTimes(message.MessageId, fixture.RetryLimit + 1);

        var cloudEventId = await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await fixture.Identity.WaitForErrorQueueAsync(Queue, cloudEventId)).ShouldNotBeNull();
        (await ReadStatusAsync(processed)).ShouldBe(("persisted", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_WhenEveryAttemptFails_PublishesFailedOnceAndDeadLetters()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        fixture.PersistFaults.FailTimes(message.MessageId, int.MaxValue);

        var cloudEventId = await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        (await fixture.Identity.WaitForErrorQueueAsync(Queue, cloudEventId))
            .ShouldNotBeNull().ShouldContainKey(RetryCountHeader);
        using var json = await fixture.Identity.ReadJsonAsync(processed);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(message.MessageId);
        data.GetProperty("status").GetString().ShouldBe("failed");
        data.GetProperty("recipient_id").GetString().ShouldBe(chat.PeerId);
        data.GetProperty("reason").ValueKind.ShouldBe(JsonValueKind.Null);
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Fact]
    public async Task MessageCreated_WhenTheSaveFailsUnexpectedly_PublishesFailedAfterEightRetries()
    {
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);
        var message = MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId);
        fixture.PersistFaults.FailUnexpectedly(message.MessageId);

        var cloudEventId = await fixture.Identity.PublishAsync(CreatedExchange, CreatedType, message);

        var headers = (await fixture.Identity.WaitForErrorQueueAsync(Queue, cloudEventId)).ShouldNotBeNull();
        Convert.ToInt32(headers[RetryCountHeader]).ShouldBe(8);
        (await ReadStatusAsync(processed)).ShouldBe(("failed", message.MessageId));
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    [Theory]
    [MemberData(nameof(InvalidEventNames))]
    public async Task InvalidMessageCreated_IsDeadLetteredWithoutRetriesOrAnEvent(string invalidEvent)
    {
        var (type, data) = InvalidEvents[invalidEvent];
        var chat = await fixture.StartConversationAsync();
        var processed = await fixture.Identity.BindQueueAsync(ProcessedExchange);

        var cloudEventId = await fixture.Identity.PublishAsync(
            CreatedExchange, type, data(MessageData.New(chat.ConversationId, chat.UserId, chat.PeerId)));

        (await fixture.Identity.WaitForErrorQueueAsync(Queue, cloudEventId))
            .ShouldNotBeNull().ShouldNotContainKey(RetryCountHeader);
        await Task.Delay(SilenceWindow);
        (await fixture.Identity.CountMessagesAsync(processed)).ShouldBe(0u);
    }

    private async Task<(string Status, string MessageId)> ReadStatusAsync(string queue)
    {
        using var json = await fixture.Identity.ReadJsonAsync(queue);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        return (data.GetProperty("status").GetString()!, data.GetProperty("message_id").GetString()!);
    }

    public sealed record MessageData(
        [property: JsonPropertyName("message_id")] string MessageId,
        [property: JsonPropertyName("conversation_id")] string ConversationId,
        [property: JsonPropertyName("sender_id")] string SenderId,
        [property: JsonPropertyName("recipient_id")] string RecipientId,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("replied_to")] string? RepliedTo,
        [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
        [property: JsonPropertyName("kind")] string? Kind = null,
        [property: JsonPropertyName("call")] CallData? Call = null)
    {
        public MessageData AsCall() => this with { Content = "", Kind = "call", Call = CallData.Missed() };

        public static MessageData New(string conversationId, string senderId, string recipientId)
        {
            var now = DateTimeOffset.UtcNow;
            var at = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
            return new MessageData(Ulid.NewUlid(at).ToString(), conversationId, senderId, recipientId, "test", null, at);
        }
    }

    public sealed record CallData(
        [property: JsonPropertyName("call_id")] string CallId,
        [property: JsonPropertyName("outcome")] string Outcome,
        [property: JsonPropertyName("duration_seconds")] int? DurationSeconds)
    {
        public static CallData Missed() => new(Ulid.NewUlid().ToString(), "missed", null);
    }
}
