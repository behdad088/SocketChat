using Chat.IntegrationTests.Infrastructure;
using Chat.Storage;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class EditMessageCommandTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset EditedAt = Start.AddMinutes(10);

    [Fact]
    public async Task Edit_ChangesTheContentAndKeepsThePreviousVersion()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId, content: "test");

        var before = DateTimeOffset.UtcNow;
        var result = await EditAsync(messageId, chat.UserId, "test edited");

        result.ShouldBeOfType<EditMessageResult.Applied>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Content.ShouldBe("test edited");
        message.Version.ShouldBe(2);
        message.IsEdited.ShouldBeTrue();
        message.UpdatedAt.ShouldBe(EditedAt);
        Ulid.Parse(message.RevisionId).Time.ShouldBeInRange(before.AddSeconds(-1), DateTimeOffset.UtcNow);
        var previous = (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 1)))!;
        previous.Content.ShouldBe("test");
        previous.Version.ShouldBe(1);
    }

    [Fact]
    public async Task Edit_TwiceInARow_KeepsEveryPreviousVersion()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId, content: "test 1");
        await EditAsync(messageId, chat.UserId, "test 2");

        await EditAsync(messageId, chat.UserId, "test 3");

        (await fixture.LoadAsync<MessageDocument>(messageId))!.Version.ShouldBe(3);
        (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 1)))!.Content.ShouldBe("test 1");
        (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 2)))!.Content.ShouldBe("test 2");
    }

    [Fact]
    public async Task Edit_Again_SetsANewRevision()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await EditAsync(messageId, chat.UserId, "test 2");
        var revision = (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId;

        await EditAsync(messageId, chat.UserId, "test 3");

        (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId.ShouldNotBe(revision);
    }

    [Fact]
    public async Task Edit_TheNewestMessage_UpdatesBothPreviews()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        await EditAsync(messageId, chat.UserId, "test edited");

        (await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId)).LatestMessageBody.ShouldBe("test edited");
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).LatestMessageBody.ShouldBe("test edited");
    }

    [Fact]
    public async Task Edit_AnOlderMessage_LeavesThePreviews()
    {
        var chat = await fixture.StartConversationAsync();
        var older = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, older);
        await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(2), content: "newest");

        await EditAsync(older, chat.UserId, "test edited");

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).LatestMessageBody.ShouldBe("newest");
    }

    [Fact]
    public async Task Edit_BySomeoneOtherThanTheSender_ReturnsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await EditAsync(messageId, chat.PeerUserId, "test edited");

        result.ShouldBeOfType<EditMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.Content.ShouldBe("test");
    }

    [Fact]
    public async Task Edit_ADeletedMessage_ReturnsDeleted()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteMessageCommand().Execute(
                session, new DeleteMessageParameters(messageId, chat.UserId, EditedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        var result = await EditAsync(messageId, chat.UserId, "test edited");

        result.ShouldBeOfType<EditMessageResult.Deleted>();
    }

    [Fact]
    public async Task Edit_UnknownMessage_ReturnsNotFound()
    {
        var result = await EditAsync(Ulid.NewUlid().ToString(), Guid.NewGuid().ToString(), "test edited");

        result.ShouldBeOfType<EditMessageResult.NotFound>();
    }

    [Fact]
    public async Task Edit_FromAStaleRead_IsAWriteConflictAndAppliesOnRetry()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using var slow = fixture.Store.LightweightSession();
        await new EditMessageCommand().Execute(
            slow, new EditMessageParameters(messageId, chat.UserId, "test slow", EditedAt), CancellationToken.None);

        await EditAsync(messageId, chat.UserId, "test fast");

        var conflict = await Should.ThrowAsync<Exception>(() => slow.SaveChangesAsync());
        conflict.IsWriteConflict().ShouldBeTrue();
        await EditAsync(messageId, chat.UserId, "test slow");
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Content.ShouldBe("test slow");
        message.Version.ShouldBe(3);
    }

    [Fact]
    public async Task Edit_RacingANewMessage_DoesNotDeadlock()
    {
        var chat = await fixture.StartConversationAsync();

        for (var round = 0; round < 50; round++)
        {
            var latest = MessageIdAt(2 * round + 1);
            var newer = MessageIdAt(2 * round + 2);
            await fixture.PersistAsync(chat, chat.PeerUserId, latest);
            await using var editing = fixture.Store.LightweightSession();
            await new EditMessageCommand().Execute(
                editing, new EditMessageParameters(latest, chat.PeerUserId, "test edited", EditedAt), CancellationToken.None);
            await using var persisting = fixture.Store.LightweightSession();
            await new PersistMessageCommand().Execute(
                persisting,
                new PersistMessageParameters(newer, chat.ConversationId, chat.PeerUserId, "test", null, Ulid.Parse(newer).Time),
                CancellationToken.None);

            (await PostgresFixture.SaveConcurrentlyAsync(editing, persisting)).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task Edit_AtExactlyFifteenMinutes_IsApplied()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await EditAsync(messageId, chat.UserId, "test edited", Start.AddMinutes(16));

        result.ShouldBeOfType<EditMessageResult.Applied>();
    }

    [Fact]
    public async Task Edit_AfterFifteenMinutes_IsExpired()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await EditAsync(messageId, chat.UserId, "test edited", Start.AddMinutes(16).AddMilliseconds(1));

        result.ShouldBeOfType<EditMessageResult.Expired>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Content.ShouldBe("test");
        message.Version.ShouldBe(1);
        (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 1))).ShouldBeNull();
    }

    [Fact]
    public async Task Edit_OfADeletedMessage_AfterTheWindow_IsDeleted()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteMessageCommand().Execute(
                session, new DeleteMessageParameters(messageId, chat.UserId, EditedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        var result = await EditAsync(messageId, chat.UserId, "test edited", Start.AddHours(1));

        result.ShouldBeOfType<EditMessageResult.Deleted>();
    }

    [Fact]
    public async Task Edit_CallEntry_IsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistCallAsync(chat, chat.UserId, messageId, CallOutcomes.Completed, 10);

        var result = await EditAsync(messageId, chat.UserId, "test edited");

        result.ShouldBeOfType<EditMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.Content.ShouldBe("");
    }

    private async Task<EditMessageResult> EditAsync(
        string messageId, string editorId, string content, DateTimeOffset? editedAt = null)
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new EditMessageCommand().Execute(
            session, new EditMessageParameters(messageId, editorId, content, editedAt ?? EditedAt), CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }
}
