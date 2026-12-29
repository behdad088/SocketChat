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

        (await Redis.SetContainsAsync($"chat:pending:{message.ConversationId}", message.MessageId)).ShouldBeTrue();
        var body = await Redis.StringGetAsync($"chat:pending:msg:{message.MessageId}");
        using var json = JsonDocument.Parse(body.ToString());
        json.RootElement.GetProperty("message_id").GetString().ShouldBe(message.MessageId);
        json.RootElement.GetProperty("recipient_id").GetString().ShouldBe(message.RecipientId);
        (await Redis.KeyTimeToLiveAsync($"chat:pending:{message.ConversationId}"))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
        (await Redis.KeyTimeToLiveAsync($"chat:pending:msg:{message.MessageId}"))!.Value
            .ShouldBeInRange(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task Add_Again_RefreshesTheSetTtl()
    {
        var first = NewMessage();
        await Cache.AddAsync(first);
        await Redis.KeyExpireAsync($"chat:pending:{first.ConversationId}", TimeSpan.FromSeconds(60));

        await Cache.AddAsync(NewMessage(conversationId: first.ConversationId));

        (await Redis.KeyTimeToLiveAsync($"chat:pending:{first.ConversationId}"))!.Value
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
    public async Task List_SkipsIdsWhoseBodyExpired()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);
        await Redis.KeyDeleteAsync($"chat:pending:msg:{message.MessageId}");

        (await Cache.ListAsync(message.ConversationId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_DeletesTheIdAndTheBody()
    {
        var message = NewMessage();
        await Cache.AddAsync(message);

        await Cache.RemoveAsync(message.ConversationId, message.MessageId);

        (await Redis.SetContainsAsync($"chat:pending:{message.ConversationId}", message.MessageId)).ShouldBeFalse();
        (await Redis.KeyExistsAsync($"chat:pending:msg:{message.MessageId}")).ShouldBeFalse();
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
