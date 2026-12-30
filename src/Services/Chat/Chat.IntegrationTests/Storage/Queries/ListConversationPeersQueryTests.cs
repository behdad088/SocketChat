using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Marten.Patching;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class ListConversationPeersQueryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Peers_IncludeOnlyConversationsWithAMessage()
    {
        var userId = Guid.NewGuid().ToString();
        var withMessage = await ChatAsync(userId, hasMessage: true);
        await ChatAsync(userId, hasMessage: false);
        var archived = await ChatAsync(userId, hasMessage: true, state: ChannelState.Archived);

        var peers = await ListAsync(userId);

        peers.ShouldBe([withMessage, archived], ignoreOrder: true);
    }

    [Fact]
    public async Task Peers_ForAUserWithoutConversations_AreEmpty()
    {
        var peers = await ListAsync(Guid.NewGuid().ToString());

        peers.ShouldBeEmpty();
    }

    private async Task<string> ChatAsync(string userId, bool hasMessage, ChannelState? state = null)
    {
        var peerUserId = Guid.NewGuid().ToString();
        await using var session = fixture.Store.LightweightSession();
        await new StartConversationCommand().Execute(
            session, new StartConversationParameters(userId, peerUserId, Start), CancellationToken.None);
        await session.SaveChangesAsync();

        if (hasMessage)
            session.Patch<UserChannelDocument>(UserChannelDocument.CreateId(userId, peerUserId))
                .Set(channel => channel.LastMessageId, Ulid.NewUlid(Start).ToString())
                .Set(channel => channel.LastMessageAt, Start);

        if (state is not null)
            await new SetChannelPreferencesCommand().Execute(
                session, new SetChannelPreferencesParameters(userId, peerUserId, state, false), CancellationToken.None);

        await session.SaveChangesAsync();
        return peerUserId;
    }

    private async Task<IReadOnlyList<string>> ListAsync(string userId)
    {
        await using var query = fixture.Store.QuerySession();
        return await new ListConversationPeersQuery().Execute(
            query, new ListConversationPeersParameters(userId), CancellationToken.None);
    }
}
