using Chat.IntegrationTests.Infrastructure;
using Chat.Storage;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class DeleteMessageCommandTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset DeletedAt = Start.AddMinutes(10);

    [Fact]
    public async Task Delete_ClearsTheContentAndKeepsThePreviousVersion()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId, content: "test");

        var before = DateTimeOffset.UtcNow;
        var result = await DeleteAsync(messageId, chat.UserId);

        result.ShouldBeOfType<DeleteMessageResult.Applied>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.IsDeleted.ShouldBeTrue();
        message.DeletedAt.ShouldBe(DeletedAt);
        message.Content.ShouldBeEmpty();
        message.Version.ShouldBe(2);
        Ulid.Parse(message.RevisionId).Time.ShouldBeInRange(before.AddSeconds(-1), DateTimeOffset.UtcNow);
        (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 1)))!
            .Content.ShouldBe("test");
    }

    [Fact]
    public async Task Delete_AnEditedMessage_SetsANewRevision()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new EditMessageCommand().Execute(
                session, new EditMessageParameters(messageId, chat.UserId, "test edited", DeletedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }
        var revision = (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId;

        await DeleteAsync(messageId, chat.UserId);

        (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId.ShouldNotBe(revision);
    }

    [Fact]
    public async Task Delete_AnUnreadMessage_LowersTheRecipientsUnreadCount()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(2));

        await DeleteAsync(messageId, chat.UserId);

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
    }

    [Fact]
    public async Task Delete_AMessageAlreadyRead_LeavesTheUnreadCount()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new MarkChannelReadCommand().Execute(
                session, new MarkChannelReadParameters(chat.PeerUserId, chat.UserId, messageId), CancellationToken.None);
            await session.SaveChangesAsync();
        }
        await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(2));

        await DeleteAsync(messageId, chat.UserId);

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
    }

    [Fact]
    public async Task Delete_TheNewestMessage_EmptiesBothPreviews()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        await DeleteAsync(messageId, chat.UserId);

        (await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId)).LatestMessageBody.ShouldBeEmpty();
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).LatestMessageBody.ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_Twice_IsIgnoredAndCountedOnce()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(2));
        await DeleteAsync(messageId, chat.UserId);

        var result = await DeleteAsync(messageId, chat.UserId);

        result.ShouldBeOfType<DeleteMessageResult.Ignored>();
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
    }

    [Fact]
    public async Task Delete_BySomeoneOtherThanTheSender_ReturnsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await DeleteAsync(messageId, chat.PeerUserId);

        result.ShouldBeOfType<DeleteMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_UnknownMessage_ReturnsNotFound()
    {
        var result = await DeleteAsync(Ulid.NewUlid().ToString(), Guid.NewGuid().ToString());

        result.ShouldBeOfType<DeleteMessageResult.NotFound>();
    }

    [Fact]
    public async Task Delete_RacingAnEdit_FailsTheEditWhoseRetrySeesTheDeletion()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using var editing = fixture.Store.LightweightSession();
        await new EditMessageCommand().Execute(
            editing, new EditMessageParameters(messageId, chat.UserId, "test edited", DeletedAt), CancellationToken.None);

        await DeleteAsync(messageId, chat.UserId);

        (await Should.ThrowAsync<Exception>(() => editing.SaveChangesAsync())).IsWriteConflict().ShouldBeTrue();
        await using var retry = fixture.Store.LightweightSession();
        (await new EditMessageCommand().Execute(
                retry, new EditMessageParameters(messageId, chat.UserId, "test edited", DeletedAt), CancellationToken.None))
            .ShouldBeOfType<EditMessageResult.Deleted>();
    }

    [Fact]
    public async Task Delete_RacingANewMessage_DoesNotDeadlock()
    {
        var chat = await fixture.StartConversationAsync();

        for (var round = 0; round < 50; round++)
        {
            var latest = MessageIdAt(2 * round + 1);
            var newer = MessageIdAt(2 * round + 2);
            await fixture.PersistAsync(chat, chat.PeerUserId, latest);
            await using var deleting = fixture.Store.LightweightSession();
            await new DeleteMessageCommand().Execute(
                deleting, new DeleteMessageParameters(latest, chat.PeerUserId, DeletedAt), CancellationToken.None);
            await using var persisting = fixture.Store.LightweightSession();
            await new PersistMessageCommand().Execute(
                persisting,
                new PersistMessageParameters(newer, chat.ConversationId, chat.PeerUserId, "test", null, Ulid.Parse(newer).Time),
                CancellationToken.None);

            (await PostgresFixture.SaveConcurrentlyAsync(deleting, persisting)).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task Delete_AtExactlyFifteenMinutes_IsApplied()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await DeleteAsync(messageId, chat.UserId, Start.AddMinutes(16));

        result.ShouldBeOfType<DeleteMessageResult.Applied>();
    }

    [Fact]
    public async Task Delete_AfterFifteenMinutes_IsExpired()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await DeleteAsync(messageId, chat.UserId, Start.AddMinutes(16).AddMilliseconds(1));

        result.ShouldBeOfType<DeleteMessageResult.Expired>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.IsDeleted.ShouldBeFalse();
        message.Content.ShouldBe("test");
    }

    [Fact]
    public async Task Delete_OfADeletedMessage_AfterTheWindow_IsIgnored()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await DeleteAsync(messageId, chat.UserId);

        var result = await DeleteAsync(messageId, chat.UserId, Start.AddHours(1));

        result.ShouldBeOfType<DeleteMessageResult.Ignored>();
    }

    [Fact]
    public async Task Delete_CallEntry_IsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistCallAsync(chat, chat.UserId, messageId, CallOutcomes.Missed);

        var result = await DeleteAsync(messageId, chat.UserId);

        result.ShouldBeOfType<DeleteMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.IsDeleted.ShouldBeFalse();
    }

    private async Task<DeleteMessageResult> DeleteAsync(
        string messageId, string deleterId, DateTimeOffset? deletedAt = null)
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new DeleteMessageCommand().Execute(
            session, new DeleteMessageParameters(messageId, deleterId, deletedAt ?? DeletedAt), CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }
}
