using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Redis;
using Chat.Messaging;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Redis;

[Collection(ChatApiCollection.Name)]
public class PendingMessageCacheTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private ConnectionMultiplexer _redis = null!;

    private IPendingMessageCache Cache => fixture.Factory.Services.GetRequiredService<IPendingMessageCache>();

    private IDatabase Redis => _redis.GetDatabase();

    public async Task InitializeAsync() =>
        _redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    [Fact]
    public async Task Add_StoresTheIdAndTheBody_WithTheirTtls()
    {
        var message = NewMessage();

        await Cache.AddAsync(message);

        (await Redis.SetContainsAsync(SetKey(message.ConversationId), message.MessageId)).ShouldBeTrue();
        var body = await Redis.StringGetAsync(BodyKey(message));
        using var json = JsonDocument.Parse(body.ToString());
        json.RootElement.GetProperty("message_id").GetString().ShouldBe(message.MessageId);
        json.RootElement.GetProperty("recipient_id").GetString().ShouldBe(message.RecipientId);
        (await Redis.KeyTimeToLiveAsync(SetKey(message.ConversationId)))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
        (await Redis.KeyTimeToLiveAsync(BodyKey(message)))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task Add_Again_RefreshesTheSetTtl()
    {
        var first = NewMessage();
        await Cache.AddAsync(first);
        await Redis.KeyExpireAsync(SetKey(first.ConversationId), TimeSpan.FromSeconds(60));

        await Cache.AddAsync(NewMessage(conversationId: first.ConversationId));

        (await Redis.KeyTimeToLiveAsync(SetKey(first.ConversationId)))!.Value
            .ShouldBeGreaterThan(TimeSpan.FromHours(23));
    }

    [Fact]
    public async Task List_ReturnsTheConversationsPendingMessagesInIdOrder()
    {
        var at = DateTimeOffset.UtcNow;
        var conversationId = Ulid.NewUlid().ToString();
        var third = NewMessage(conversationId, at.AddSeconds(2));
        var first = NewMessage(conversationId, at);
        var second = NewMessage(conversationId, at.AddSeconds(1));
        await Cache.AddAsync(third);
        await Cache.AddAsync(first);
        await Cache.AddAsync(second);
        await Cache.AddAsync(NewMessage());

        var pending = await Cache.ListAsync(conversationId);

        pending.ShouldBe([first, second, third]);
    }

    [Fact]
    public async Task List_SkipsIdsWhoseBodyExpiredAndRemovesThemFromTheSet()
    {
        var message = NewMessage();
        var kept = NewMessage(message.ConversationId);
        await Cache.AddAsync(message);
        await Cache.AddAsync(kept);
        await Redis.KeyDeleteAsync(BodyKey(message));

        (await Cache.ListAsync(message.ConversationId)).ShouldBe([kept]);
        (await Redis.SetMembersAsync(SetKey(message.ConversationId))).Select(id => id.ToString())
            .ShouldBe([kept.MessageId]);
    }

    [Fact]
    public async Task IsPending_WhenTheBodyExpired_IsFalseAndRemovesTheId()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Redis.KeyDeleteAsync(BodyKey(message));

        (await Cache.IsPendingAsync(message.ConversationId, message.MessageId)).ShouldBeFalse();
        (await Redis.SetContainsAsync(SetKey(message.ConversationId), message.MessageId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Add_CountsOnePublishingAttempt()
    {
        var message = NewMessage();

        await Cache.AddAsync(message);

        ((long)await Redis.StringGetAsync(PublishingKey(message))).ShouldBe(1);
        (await Redis.KeyTimeToLiveAsync(PublishingKey(message)))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task PublishSucceeded_EndsTheAttemptAndSetsTheMarkerAsLongAsThePendingEntry()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);

        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);

        ((long)await Redis.StringGetAsync(PublishingKey(message))).ShouldBe(0);
        (await Redis.KeyTimeToLiveAsync(PublishedKey(message)))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task PublishFailed_WithNoOtherAttempt_DeletesTheIdAndTheBody()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Redis.SetContainsAsync(SetKey(message.ConversationId), message.MessageId)).ShouldBeFalse();
        (await Redis.KeyExistsAsync(BodyKey(message))).ShouldBeFalse();
    }

    [Fact]
    public async Task PublishFailed_AfterAnotherAttemptPublished_KeepsTheIdAndTheBody()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.AddAsync(message);
        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Cache.ListAsync(message.ConversationId)).ShouldBe([message]);
    }

    [Fact]
    public async Task PublishFailed_WhileAnotherAttemptIsPublishing_KeepsTheIdAndTheBody()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.AddAsync(message);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Cache.ListAsync(message.ConversationId)).ShouldBe([message]);
    }

    [Fact]
    public async Task Remove_AlsoDeletesTheCounterAndTheMarker()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);

        await Cache.RemoveAsync(message.ConversationId, message.MessageId);

        (await Redis.KeyExistsAsync(PublishingKey(message))).ShouldBeFalse();
        (await Redis.KeyExistsAsync(PublishedKey(message))).ShouldBeFalse();
    }

    [Fact]
    public async Task PublishFailed_WhenItRemovesTheEntry_AlsoDeletesTheCounter()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Redis.KeyExistsAsync(PublishingKey(message))).ShouldBeFalse();
    }

    [Fact]
    public async Task PublishSucceededAndFailed_WithoutACounter_LeaveNoCounter()
    {
        var message = NewMessage();

        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);
        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Redis.KeyExistsAsync(PublishingKey(message))).ShouldBeFalse();
    }

    [Fact]
    public async Task PublishSucceeded_AfterTheEntryWasRemoved_SetsNoMarker()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.RemoveAsync(message.ConversationId, message.MessageId);

        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);

        (await Redis.KeyExistsAsync(PublishedKey(message))).ShouldBeFalse();
    }

    [Fact]
    public async Task PublishFailed_OnAResendAfterTheEntryWasProcessed_RemovesIt()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.PublishSucceededAsync(message.ConversationId, message.MessageId);
        await Cache.RemoveAsync(message.ConversationId, message.MessageId);
        await Cache.AddAsync(message);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Cache.ListAsync(message.ConversationId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task PublishFailed_OnAResendAfterAMissedSuccessAndProcessing_RemovesIt()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Cache.RemoveAsync(message.ConversationId, message.MessageId);
        await Cache.AddAsync(message);

        await Cache.PublishFailedAsync(message.ConversationId, message.MessageId);

        (await Cache.ListAsync(message.ConversationId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_DeletesTheIdAndTheBody()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);

        await Cache.RemoveAsync(message.ConversationId, message.MessageId);

        (await Redis.SetContainsAsync(SetKey(message.ConversationId), message.MessageId)).ShouldBeFalse();
        (await Redis.KeyExistsAsync(BodyKey(message))).ShouldBeFalse();
        (await Cache.IsPendingAsync(message.ConversationId, message.MessageId)).ShouldBeFalse();
    }

    [Fact]
    public async Task IsPending_AfterAdd_IsTrue()
    {
        var message = NewMessage();

        await Cache.AddAsync(message);

        (await Cache.IsPendingAsync(message.ConversationId, message.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task ReserveCorrelation_FirstCall_StoresTheCandidate()
    {
        var sender = Guid.NewGuid().ToString();
        var candidate = NewMessage(senderId: sender);

        var reserved = await Cache.ReserveCorrelationAsync(sender, "test", candidate);

        reserved.ShouldBe(candidate);
        (await Redis.KeyTimeToLiveAsync($"chat:correlation:{sender}:test"))!.Value
            .ShouldBeInRange(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task ReserveCorrelation_SecondCall_ReturnsTheFirstEvent()
    {
        var sender = Guid.NewGuid().ToString();
        var first = NewMessage(senderId: sender);
        await Cache.ReserveCorrelationAsync(sender, "test", first);

        var reserved = await Cache.ReserveCorrelationAsync(
            sender, "test", NewMessage(first.ConversationId, senderId: sender) with { Content = "test 2" });

        reserved.ShouldBe(first);
    }

    [Fact]
    public async Task ReserveCorrelation_IsPerSender()
    {
        var (sender, otherSender) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await Cache.ReserveCorrelationAsync(sender, "test", NewMessage(senderId: sender));
        var other = NewMessage(senderId: otherSender);

        (await Cache.ReserveCorrelationAsync(otherSender, "test", other)).ShouldBe(other);
    }

    [Fact]
    public async Task ReserveCorrelation_TwentyAtOnce_AllReturnTheSameEvent()
    {
        var sender = Guid.NewGuid().ToString();
        var conversationId = Ulid.NewUlid().ToString();

        var reserved = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Cache.ReserveCorrelationAsync(sender, "test", NewMessage(conversationId, senderId: sender))));

        reserved.Select(message => message.MessageId).Distinct().Count().ShouldBe(1);
    }

    // The braces are a Redis Cluster hash tag: a conversation's set and bodies hash to one slot.
    private static string SetKey(string conversationId) => $"chat:pending:{{{conversationId}}}";

    private static string BodyKey(MessageCreatedEvent message) =>
        $"chat:pending:{{{message.ConversationId}}}:msg:{message.MessageId}";

    private static string PublishedKey(MessageCreatedEvent message) =>
        $"chat:pending:{{{message.ConversationId}}}:published:{message.MessageId}";

    private static string PublishingKey(MessageCreatedEvent message) =>
        $"chat:pending:{{{message.ConversationId}}}:publishing:{message.MessageId}";

    private static MessageCreatedEvent NewMessage(
        string? conversationId = null, DateTimeOffset? createdAt = null, string? senderId = null)
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        return new MessageCreatedEvent(
            Ulid.NewUlid(at).ToString(),
            conversationId ?? Ulid.NewUlid().ToString(),
            senderId ?? Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            "test",
            null,
            new DateTimeOffset(at.UtcTicks - at.UtcTicks % TimeSpan.TicksPerMillisecond, TimeSpan.Zero));
    }
}
