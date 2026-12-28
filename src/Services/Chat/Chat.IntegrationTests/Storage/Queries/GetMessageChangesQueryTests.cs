using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten.Patching;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class GetMessageChangesQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Changes_ReturnNewMessagesFromTheCheckpointOn()
    {
        var chat = await fixture.StartConversationAsync();
        var ids = new[] { 10, 20, 30, 40 }.Select(MessageIdAt).ToList();
        foreach (var id in ids)
            await fixture.PersistAsync(chat, chat.UserId, id);

        var changes = await ChangesAsync(new MessageCheckpoint(chat.ConversationId, ids[1], null));

        var conversation = changes.ShouldHaveSingleItem();
        conversation.ConversationId.ShouldBe(chat.ConversationId);
        conversation.NewMessages.Select(message => message.Id).ShouldBe([ids[1], ids[2], ids[3]]);
        conversation.ChangedMessages.ShouldBeEmpty();
        conversation.IsComplete.ShouldBeTrue();
    }

    [Fact]
    public async Task Changes_FromTheZeroUlid_ReturnEveryMessage()
    {
        var chat = await fixture.StartConversationAsync();
        var ids = new[] { 10, 20 }.Select(MessageIdAt).ToList();
        foreach (var id in ids)
            await fixture.PersistAsync(chat, chat.UserId, id);
        var zero = Ulid.Empty.ToString();

        var changes = await ChangesAsync(new MessageCheckpoint(chat.ConversationId, zero, zero));

        changes.Single().NewMessages.Select(message => message.Id).ShouldBe(ids);
    }

    [Fact]
    public async Task Changes_ReturnOlderMessagesWhoseRevisionPassedTheCheckpoint()
    {
        var chat = await fixture.StartConversationAsync();
        var edited = MessageIdAt(10);
        var editedBeforeTheCheckpoint = MessageIdAt(20);
        var lastSeen = MessageIdAt(30);
        foreach (var id in new[] { edited, editedBeforeTheCheckpoint, lastSeen })
            await fixture.PersistAsync(chat, chat.UserId, id);
        await SetRevisionAsync(editedBeforeTheCheckpoint, minute: 25);
        await SetRevisionAsync(edited, minute: 40);

        var changes = await ChangesAsync(
            new MessageCheckpoint(chat.ConversationId, lastSeen, LastSeenRevisionId: MessageIdAt(35)));

        changes.Single().ChangedMessages.Select(message => message.Id).ShouldBe([edited]);
    }

    [Fact]
    public async Task Changes_WithoutARevisionCheckpoint_ReturnEveryRevisedOlderMessage()
    {
        var chat = await fixture.StartConversationAsync();
        var revised = MessageIdAt(10);
        var lastSeen = MessageIdAt(30);
        foreach (var id in new[] { revised, MessageIdAt(20), lastSeen })
            await fixture.PersistAsync(chat, chat.UserId, id);
        await SetRevisionAsync(revised, minute: 25);

        var changes = await ChangesAsync(new MessageCheckpoint(chat.ConversationId, lastSeen, null));

        changes.Single().ChangedMessages.Select(message => message.Id).ShouldBe([revised]);
    }

    [Fact]
    public async Task Changes_IncludeAMessageSavedLateWithinTheSafetyWindow()
    {
        var chat = await fixture.StartConversationAsync();
        var lastSeen = MessageIdAt(30);
        await fixture.PersistAsync(chat, chat.UserId, lastSeen);
        var mintedJustBefore = Ulid.NewUlid(Start.AddMinutes(30).AddSeconds(-30)).ToString();
        var mintedLongBefore = Ulid.NewUlid(Start.AddMinutes(28)).ToString();

        await fixture.PersistAsync(chat, chat.PeerUserId, mintedJustBefore);
        await fixture.PersistAsync(chat, chat.PeerUserId, mintedLongBefore);
        var changes = await ChangesAsync(new MessageCheckpoint(chat.ConversationId, lastSeen, null));

        changes.Single().NewMessages.Select(message => message.Id).ShouldBe([mintedJustBefore, lastSeen]);
    }

    [Fact]
    public async Task Changes_IncludeARevisionSavedLateWithinTheSafetyWindow()
    {
        var chat = await fixture.StartConversationAsync();
        var message = MessageIdAt(10);
        var lastSeen = MessageIdAt(30);
        await fixture.PersistAsync(chat, chat.UserId, message);
        await fixture.PersistAsync(chat, chat.UserId, lastSeen);
        await SetRevisionAsync(message, minute: 39.5);

        var changes = await ChangesAsync(
            new MessageCheckpoint(chat.ConversationId, lastSeen, LastSeenRevisionId: MessageIdAt(40)));

        changes.Single().ChangedMessages.Select(changed => changed.Id).ShouldBe([message]);
    }

    [Fact]
    public async Task Changes_ForSeveralConversations_AreReturnedPerConversation()
    {
        var first = await fixture.StartConversationAsync();
        var second = await fixture.StartConversationAsync();
        var firstNew = MessageIdAt(20);
        var secondNew = MessageIdAt(40);
        await fixture.PersistAsync(first, first.UserId, firstNew);
        await fixture.PersistAsync(second, second.UserId, secondNew);

        var changes = await ChangesAsync(
            new MessageCheckpoint(first.ConversationId, MessageIdAt(10), null),
            new MessageCheckpoint(second.ConversationId, MessageIdAt(30), null));

        changes.Select(conversation => (conversation.ConversationId, conversation.NewMessages.Single().Id))
            .ShouldBe([(first.ConversationId, firstNew), (second.ConversationId, secondNew)]);
    }

    [Fact]
    public async Task Changes_MoreThanTheLimit_AreMarkedIncomplete()
    {
        var chat = await fixture.StartConversationAsync();
        foreach (var minute in new[] { 20, 30, 40, 50 })
            await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(minute));

        var changes = await ChangesAsync(limit: 3, new MessageCheckpoint(chat.ConversationId, MessageIdAt(10), null));

        changes.Single().NewMessages.Count.ShouldBe(3);
        changes.Single().IsComplete.ShouldBeFalse();
    }

    [Fact]
    public async Task Changes_MoreChangedMessagesThanTheLimit_AreMarkedIncomplete()
    {
        var chat = await fixture.StartConversationAsync();
        foreach (var id in new[] { 10, 20, 30, 40 }.Select(MessageIdAt))
        {
            await fixture.PersistAsync(chat, chat.UserId, id);
            await SetRevisionAsync(id, minute: 60);
        }

        var changes = await ChangesAsync(
            limit: 3, new MessageCheckpoint(chat.ConversationId, MessageIdAt(50), LastSeenRevisionId: MessageIdAt(50)));

        changes.Single().ChangedMessages.Count.ShouldBe(3);
        changes.Single().IsComplete.ShouldBeFalse();
    }

    [Theory]
    [InlineData("not-a-ulid")]
    [InlineData("01kx6y4mjq9512txyzb2cthgp5")]
    public async Task Changes_WithACheckpointThatIsNotAnUppercaseUlid_Throw(string lastSeenId)
    {
        await Should.ThrowAsync<ArgumentException>(() =>
            ChangesAsync(new MessageCheckpoint(Ulid.NewUlid().ToString(), lastSeenId, null)));
    }

    [Fact]
    public async Task Changes_UseTheConversationIndexes()
    {
        var logger = new RecordingSessionLogger();
        await using var query = fixture.Store.QuerySession();
        query.Logger = logger;

        await new GetMessageChangesQuery().Execute(
            query,
            new GetMessageChangesParameters(
                [new MessageCheckpoint(Ulid.NewUlid().ToString(), MessageIdAt(10), MessageIdAt(20))], Limit: 100),
            CancellationToken.None);

        logger.Commands.Count.ShouldBe(2);
        (await fixture.ExplainWithoutSeqScanAsync(logger.Commands[0]))
            .ShouldContain("mt_doc_messagedocument_idx_conversation_id_id");
        (await fixture.ExplainWithoutSeqScanAsync(logger.Commands[1]))
            .ShouldContain("mt_doc_messagedocument_idx_conversation_id");
    }

    private async Task SetRevisionAsync(string messageId, double minute)
    {
        await using var session = fixture.Store.LightweightSession();
        session.Patch<MessageDocument>(messageId)
            .Set(message => message.RevisionId, Ulid.NewUlid(Start.AddMinutes(minute)).ToString());
        await session.SaveChangesAsync();
    }

    private Task<IReadOnlyList<ConversationChanges>> ChangesAsync(params MessageCheckpoint[] checkpoints) =>
        ChangesAsync(limit: 100, checkpoints);

    private async Task<IReadOnlyList<ConversationChanges>> ChangesAsync(int limit, params MessageCheckpoint[] checkpoints)
    {
        await using var query = fixture.Store.QuerySession();
        return await new GetMessageChangesQuery().Execute(
            query, new GetMessageChangesParameters(checkpoints, limit), CancellationToken.None);
    }
}
