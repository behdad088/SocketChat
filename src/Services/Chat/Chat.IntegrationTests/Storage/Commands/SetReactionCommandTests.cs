using Chat.IntegrationTests.Infrastructure;
using Chat.Storage;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class SetReactionCommandTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset ReactedAt = Start.AddMinutes(10);

    [Fact]
    public async Task Set_AddsTheReactionWithANewRevisionAndTheSameVersion()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var before = DateTimeOffset.UtcNow;
        var result = await SetAsync(messageId, chat.PeerUserId, "👍");

        result.ShouldBeOfType<SetReactionResult.Applied>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Reactions.ShouldBe([new UserReaction { UserId = chat.PeerUserId, Emoji = "👍", CreatedAt = ReactedAt }]);
        Ulid.Parse(message.RevisionId).Time.ShouldBeInRange(before.AddSeconds(-1), DateTimeOffset.UtcNow);
        message.Version.ShouldBe(1);
        (await fixture.LoadAsync<MessageVersionDocument>(MessageVersionDocument.CreateId(messageId, 1))).ShouldBeNull();
    }

    [Fact]
    public async Task Set_AgainWithAnotherEmoji_ReplacesTheUsersReaction()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await SetAsync(messageId, chat.PeerUserId, "👍");

        await SetAsync(messageId, chat.PeerUserId, "❤️");

        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions!.Select(reaction => reaction.Emoji)
            .ShouldBe(["❤️"]);
    }

    [Fact]
    public async Task Set_AgainWithAnotherEmoji_SetsANewRevision()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await SetAsync(messageId, chat.PeerUserId, "👍");
        var revision = (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId;

        await SetAsync(messageId, chat.PeerUserId, "❤️");

        (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId.ShouldNotBe(revision);
    }

    [Fact]
    public async Task Set_TheSameEmojiAgain_IsIgnored()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await SetAsync(messageId, chat.PeerUserId, "👍");
        var revision = (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId;

        var result = await SetAsync(messageId, chat.PeerUserId, "👍");

        result.ShouldBeOfType<SetReactionResult.Ignored>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId.ShouldBe(revision);
    }

    [Fact]
    public async Task Set_ByBothUsers_KeepsBothReactions()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        await SetAsync(messageId, chat.UserId, "👍");
        await SetAsync(messageId, chat.PeerUserId, "❤️");

        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions!
            .Select(reaction => (reaction.UserId, reaction.Emoji))
            .ShouldBe([(chat.UserId, "👍"), (chat.PeerUserId, "❤️")], ignoreOrder: true);
    }

    [Fact]
    public async Task Set_ByBothUsersAtOnce_IsAWriteConflictAndKeepsBothOnRetry()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using var slow = fixture.Store.LightweightSession();
        await new SetReactionCommand().Execute(
            slow, new SetReactionParameters(messageId, chat.UserId, "👍", ReactedAt), CancellationToken.None);

        await SetAsync(messageId, chat.PeerUserId, "❤️");

        (await Should.ThrowAsync<Exception>(() => slow.SaveChangesAsync())).IsWriteConflict().ShouldBeTrue();
        await SetAsync(messageId, chat.UserId, "👍");
        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions!.Length.ShouldBe(2);
    }

    [Fact]
    public async Task Set_RacingAnEdit_IsAWriteConflictAndKeepsTheEditOnRetry()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using var slow = fixture.Store.LightweightSession();
        await new SetReactionCommand().Execute(
            slow, new SetReactionParameters(messageId, chat.PeerUserId, "👍", ReactedAt), CancellationToken.None);

        await using (var session = fixture.Store.LightweightSession())
        {
            await new EditMessageCommand().Execute(
                session, new EditMessageParameters(messageId, chat.UserId, "test edited", ReactedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        (await Should.ThrowAsync<Exception>(() => slow.SaveChangesAsync())).IsWriteConflict().ShouldBeTrue();
        await SetAsync(messageId, chat.PeerUserId, "👍");
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Content.ShouldBe("test edited");
        message.Reactions!.ShouldHaveSingleItem().Emoji.ShouldBe("👍");
    }

    [Fact]
    public async Task Set_BySomeoneOutsideTheConversation_ReturnsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await SetAsync(messageId, Guid.NewGuid().ToString(), "👍");

        result.ShouldBeOfType<SetReactionResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions.ShouldBeNull();
    }

    [Fact]
    public async Task Set_OnADeletedMessage_ReturnsDeleted()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteMessageCommand().Execute(
                session, new DeleteMessageParameters(messageId, chat.UserId, ReactedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        var result = await SetAsync(messageId, chat.PeerUserId, "👍");

        result.ShouldBeOfType<SetReactionResult.Deleted>();
    }

    [Fact]
    public async Task Set_UnknownMessage_ReturnsNotFound()
    {
        var result = await SetAsync(Ulid.NewUlid().ToString(), Guid.NewGuid().ToString(), "👍");

        result.ShouldBeOfType<SetReactionResult.NotFound>();
    }

    [Fact]
    public async Task SetReaction_OnACallEntry_IsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistCallAsync(chat, chat.UserId, messageId, CallOutcomes.Completed, 10);

        var result = await SetAsync(messageId, chat.PeerUserId, "👍");

        result.ShouldBeOfType<SetReactionResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions.ShouldBeNull();
    }

    private async Task<SetReactionResult> SetAsync(string messageId, string userId, string emoji)
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new SetReactionCommand().Execute(
            session, new SetReactionParameters(messageId, userId, emoji, ReactedAt), CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }
}
