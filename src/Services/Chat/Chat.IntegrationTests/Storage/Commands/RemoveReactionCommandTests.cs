using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class RemoveReactionCommandTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset ReactedAt = Start.AddHours(1);
    private static readonly DateTimeOffset DeletedAt = Start.AddMinutes(10);

    [Fact]
    public async Task Remove_ClearsTheUsersReactionWithANewRevision()
    {
        var (chat, messageId) = await MessageWithReactionAsync();
        var revision = (await fixture.LoadAsync<MessageDocument>(messageId))!.RevisionId;

        var before = DateTimeOffset.UtcNow;
        var result = await RemoveAsync(messageId, chat.PeerUserId);

        result.ShouldBeOfType<RemoveReactionResult.Applied>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Reactions.ShouldBeNull();
        message.RevisionId.ShouldNotBe(revision);
        Ulid.Parse(message.RevisionId).Time.ShouldBeInRange(before.AddSeconds(-1), DateTimeOffset.UtcNow);
        message.Version.ShouldBe(1);
    }

    [Fact]
    public async Task Remove_KeepsTheOtherUsersReaction()
    {
        var (chat, messageId) = await MessageWithReactionAsync();
        await using (var session = fixture.Store.LightweightSession())
        {
            await new SetReactionCommand().Execute(
                session, new SetReactionParameters(messageId, chat.UserId, "❤️", ReactedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await RemoveAsync(messageId, chat.PeerUserId);

        (await fixture.LoadAsync<MessageDocument>(messageId))!.Reactions!.ShouldHaveSingleItem().UserId.ShouldBe(chat.UserId);
    }

    [Fact]
    public async Task Remove_WhenTheUserHasNoReaction_IsIgnored()
    {
        var (chat, messageId) = await MessageWithReactionAsync();

        var result = await RemoveAsync(messageId, chat.UserId);

        result.ShouldBeOfType<RemoveReactionResult.Ignored>();
    }

    [Fact]
    public async Task Remove_OnADeletedMessage_ReturnsDeleted()
    {
        var (chat, messageId) = await MessageWithReactionAsync();
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteMessageCommand().Execute(
                session, new DeleteMessageParameters(messageId, chat.UserId, DeletedAt), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        var result = await RemoveAsync(messageId, chat.PeerUserId);

        result.ShouldBeOfType<RemoveReactionResult.Deleted>();
    }

    [Fact]
    public async Task Remove_UnknownMessage_ReturnsNotFound()
    {
        var result = await RemoveAsync(Ulid.NewUlid().ToString(), Guid.NewGuid().ToString());

        result.ShouldBeOfType<RemoveReactionResult.NotFound>();
    }

    private async Task<(TestConversation Chat, string MessageId)> MessageWithReactionAsync()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);
        await using var session = fixture.Store.LightweightSession();
        await new SetReactionCommand().Execute(
            session, new SetReactionParameters(messageId, chat.PeerUserId, "👍", ReactedAt), CancellationToken.None);
        await session.SaveChangesAsync();
        return (chat, messageId);
    }

    private async Task<RemoveReactionResult> RemoveAsync(string messageId, string userId)
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new RemoveReactionCommand().Execute(
            session, new RemoveReactionParameters(messageId, userId), CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }
}
