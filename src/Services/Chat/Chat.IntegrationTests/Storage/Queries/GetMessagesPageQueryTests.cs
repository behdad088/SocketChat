using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Queries;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class GetMessagesPageQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Page_ReturnsNewestFirstWithACursorToOlderMessages()
    {
        var chat = await fixture.StartConversationAsync();
        var ids = Enumerable.Range(1, 5).Select(MessageIdAt).ToList();
        foreach (var id in ids)
            await fixture.PersistAsync(chat, chat.UserId, id);

        var page1 = await PageAsync(chat.ConversationId, before: null, limit: 2);
        var page2 = await PageAsync(chat.ConversationId, page1.Next, limit: 2);
        var page3 = await PageAsync(chat.ConversationId, page2.Next, limit: 2);

        page1.Messages.Select(message => message.Id).ShouldBe([ids[4], ids[3]]);
        page2.Messages.Select(message => message.Id).ShouldBe([ids[2], ids[1]]);
        page3.Messages.Select(message => message.Id).ShouldBe([ids[0]]);
        page3.Next.ShouldBeNull();
    }

    [Fact]
    public async Task Page_ReturnsOnlyTheConversationsMessages()
    {
        var chat = await fixture.StartConversationAsync();
        var other = await fixture.StartConversationAsync();
        var mine = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, mine);
        await fixture.PersistAsync(other, other.UserId, MessageIdAt(2));

        var page = await PageAsync(chat.ConversationId, before: null, limit: 20);

        page.Messages.Select(message => message.Id).ShouldBe([mine]);
    }

    [Fact]
    public async Task Page_WithAZeroLimit_Throws()
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() =>
            PageAsync(Ulid.NewUlid().ToString(), before: null, limit: 0));
    }

    [Fact]
    public async Task Page_UsesTheConversationIdIdIndex()
    {
        var logger = new RecordingSessionLogger();
        await using var query = fixture.Store.QuerySession();
        query.Logger = logger;

        await new GetMessagesPageQuery().Execute(
            query, new GetMessagesPageParameters(Ulid.NewUlid().ToString(), Ulid.NewUlid().ToString(), 50),
            CancellationToken.None);

        (await fixture.ExplainWithoutSeqScanAsync(logger.Commands.Single()))
            .ShouldContain("mt_doc_messagedocument_idx_conversation_id_id");
    }

    private async Task<GetMessagesPageResult> PageAsync(string conversationId, string? before, int limit)
    {
        await using var query = fixture.Store.QuerySession();
        return await new GetMessagesPageQuery().Execute(
            query, new GetMessagesPageParameters(conversationId, before, limit), CancellationToken.None);
    }
}
