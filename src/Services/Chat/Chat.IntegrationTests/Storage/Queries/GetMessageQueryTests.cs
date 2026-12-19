using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Queries;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class GetMessageQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task GetMessage_PersistedMessage_ReturnsIt()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId, content: "hello test");

        var result = await ExecuteAsync(messageId);

        var message = result.ShouldBeOfType<GetMessageResult.Success>().Message;
        message.Id.ShouldBe(messageId);
        message.Content.ShouldBe("hello test");
    }

    [Fact]
    public async Task GetMessage_UnknownId_ReturnsNotFound()
    {
        var result = await ExecuteAsync(Ulid.NewUlid().ToString());

        result.ShouldBeOfType<GetMessageResult.NotFound>();
    }

    private async Task<GetMessageResult> ExecuteAsync(string messageId)
    {
        await using var query = fixture.Store.QuerySession();
        return await new GetMessageQuery().Execute(query, new GetMessageParameters(messageId), CancellationToken.None);
    }
}
