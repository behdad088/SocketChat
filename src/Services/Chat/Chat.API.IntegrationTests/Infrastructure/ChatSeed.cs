using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class ChatSeed(IServiceProvider services)
{
    private IDocumentStore Store => services.GetRequiredService<IDocumentStore>();

    public async Task<string> ProfileAsync(
        string? firstname = null, string? lastname = null, string? email = null, bool? emailConfirmed = true)
    {
        var userId = Guid.NewGuid().ToString();
        await WriteAsync(session => services.GetRequiredService<UpsertProfile>()(
            session,
            new UpsertProfileParameters(
                userId, "test", email ?? $"test-{userId}@test.com", firstname, lastname, null, 1, emailConfirmed),
            CancellationToken.None));
        return userId;
    }

    public Task DeleteProfileAsync(string userId) =>
        WriteAsync(session => services.GetRequiredService<DeleteUserData>()(
            session, new DeleteUserDataParameters(userId, 2, DateTimeOffset.UtcNow), CancellationToken.None));

    public async Task SetLastOnlineAsync(string userId, DateTimeOffset lastOnline)
    {
        await using var session = Store.LightweightSession();
        services.GetRequiredService<SetLastOnline>()(session, new SetLastOnlineParameters(userId, lastOnline));
        await session.SaveChangesAsync();
    }

    public async Task SetReadReceiptsAsync(string userId, bool readReceipts) =>
        await WriteAsync(session => services.GetRequiredService<SetReadReceipts>()(
            session, new SetReadReceiptsParameters(userId, readReceipts), CancellationToken.None));

    public async Task MarkReadAsync(string userId, string peerUserId, string messageId)
    {
        var result = await WriteAsync(session => services.GetRequiredService<MarkChannelRead>()(
            session, new MarkChannelReadParameters(userId, peerUserId, messageId), CancellationToken.None));
        result.ShouldBeOfType<MarkChannelReadResult.Applied>();
    }

    public async Task<string> PushSubscriptionAsync(string userId)
    {
        var endpoint = $"https://push.test/{Guid.NewGuid():N}";
        await using var session = Store.LightweightSession();
        await services.GetRequiredService<SavePushSubscription>()(
            session,
            new SavePushSubscriptionParameters(userId, endpoint, "p256dh", "auth", DateTimeOffset.UtcNow),
            CancellationToken.None);
        await session.SaveChangesAsync();
        return endpoint;
    }

    public async Task<string> ConversationAsync(string userId, string peerUserId)
    {
        var result = await WriteAsync(session => services.GetRequiredService<StartConversation>()(
            session, new StartConversationParameters(userId, peerUserId, DateTimeOffset.UtcNow), CancellationToken.None));
        return result.ConversationId;
    }

    public async Task<string> MessageAsync(
        string conversationId, string senderId, string content = "test", DateTimeOffset? createdAt = null)
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        var messageId = Ulid.NewUlid(at).ToString();
        var result = await WriteAsync(session => services.GetRequiredService<PersistMessage>()(
            session,
            new PersistMessageParameters(messageId, conversationId, senderId, content, null, at),
            CancellationToken.None));
        result.ShouldBeOfType<PersistMessageResult.Persisted>();
        return messageId;
    }

    public async Task<string> CallEntryAsync(
        string conversationId, string callerId, string outcome, int? durationSeconds = null,
        DateTimeOffset? createdAt = null)
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        var messageId = Ulid.NewUlid(at).ToString();
        var call = new CallRecord { CallId = "call-" + messageId, Outcome = outcome, DurationSeconds = durationSeconds };
        var result = await WriteAsync(session => services.GetRequiredService<PersistMessage>()(
            session,
            new PersistMessageParameters(messageId, conversationId, callerId, "", null, at, call),
            CancellationToken.None));
        result.ShouldBeOfType<PersistMessageResult.Persisted>();
        return messageId;
    }

    public async Task SetPreferencesAsync(string userId, string peerUserId, ChannelState? state, bool? isPinned)
    {
        var result = await WriteAsync(session => services.GetRequiredService<SetChannelPreferences>()(
            session, new SetChannelPreferencesParameters(userId, peerUserId, state, isPinned), CancellationToken.None));
        result.ShouldBeOfType<SetChannelPreferencesResult.Applied>();
    }

    public async Task DeleteMessageAsync(string messageId, string deleterId)
    {
        var result = await WriteAsync(session => services.GetRequiredService<DeleteMessage>()(
            session, new DeleteMessageParameters(messageId, deleterId, DateTimeOffset.UtcNow), CancellationToken.None));
        result.ShouldBeOfType<DeleteMessageResult.Applied>();
    }

    public async Task EditMessageAsync(string messageId, string editorId, string content)
    {
        var result = await WriteAsync(session => services.GetRequiredService<EditMessage>()(
            session, new EditMessageParameters(messageId, editorId, content, DateTimeOffset.UtcNow), CancellationToken.None));
        result.ShouldBeOfType<EditMessageResult.Applied>();
    }

    private async Task<T> WriteAsync<T>(Func<IDocumentSession, Task<T>> write)
    {
        await using var session = Store.LightweightSession();
        var result = await write(session);
        await session.SaveChangesAsync();
        return result;
    }
}
