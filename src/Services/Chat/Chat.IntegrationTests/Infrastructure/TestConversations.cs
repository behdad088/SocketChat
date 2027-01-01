using Chat.Storage.Commands;
using Chat.Storage.Documents;

namespace Chat.IntegrationTests.Infrastructure;

public sealed record TestConversation(string UserId, string PeerUserId, string ConversationId);

public static class TestConversations
{
    public static readonly DateTimeOffset Start = new(2026, 10, 10, 8, 0, 0, TimeSpan.Zero);

    // Message ids are ULIDs created at Start + minute, so they sort by the minute they were sent.
    public static string MessageIdAt(int minute) => Ulid.NewUlid(Start.AddMinutes(minute)).ToString();

    public static async Task<TestConversation> StartConversationAsync(this PostgresFixture fixture)
    {
        var userId = Guid.NewGuid().ToString();
        var peerUserId = Guid.NewGuid().ToString();
        await using var session = fixture.Store.LightweightSession();
        var result = await new StartConversationCommand().Execute(
            session, new StartConversationParameters(userId, peerUserId, Start), CancellationToken.None);
        await session.SaveChangesAsync();
        return new TestConversation(userId, peerUserId, result.ConversationId);
    }

    public static async Task<PersistMessageResult> PersistAsync(
        this PostgresFixture fixture, TestConversation chat, string senderId, string messageId, string content = "test")
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new PersistMessageCommand().Execute(
            session,
            new PersistMessageParameters(messageId, chat.ConversationId, senderId, content, null, Ulid.Parse(messageId).Time),
            CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }

    public static async Task<PersistMessageResult> PersistCallAsync(
        this PostgresFixture fixture, TestConversation chat, string callerId, string messageId, string outcome,
        int? durationSeconds = null)
    {
        await using var session = fixture.Store.LightweightSession();
        var call = new CallRecord { CallId = "call-" + messageId, Outcome = outcome, DurationSeconds = durationSeconds };
        var result = await new PersistMessageCommand().Execute(
            session,
            new PersistMessageParameters(
                messageId, chat.ConversationId, callerId, "", null, Ulid.Parse(messageId).Time, call),
            CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }

    public static async Task<UserChannelDocument> LoadChannelAsync(this PostgresFixture fixture, string userId, string peerUserId)
    {
        await using var query = fixture.Store.QuerySession();
        return (await query.LoadAsync<UserChannelDocument>(UserChannelDocument.CreateId(userId, peerUserId)))!;
    }

    public static async Task<T?> LoadAsync<T>(this PostgresFixture fixture, string id) where T : notnull
    {
        await using var query = fixture.Store.QuerySession();
        return await query.LoadAsync<T>(id);
    }
}
