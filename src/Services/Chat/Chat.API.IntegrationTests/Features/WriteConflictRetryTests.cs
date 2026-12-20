using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Features;
using Chat.Storage.Documents;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class WriteConflictRetryTests(ChatApiFixture fixture)
{
    private IDocumentStore Store => fixture.Factory.Services.GetRequiredService<IDocumentStore>();

    [Fact]
    public async Task RunAsync_WhenTheFirstSaveConflicts_RetriesAndSaves()
    {
        var existingId = await StoreConversationAsync();
        var attempts = 0;

        var result = await WriteConflictRetry.RunAsync(Store, session =>
        {
            attempts++;
            session.Insert(Conversation(attempts == 1 ? existingId : Ulid.NewUlid().ToString()));
            return Task.FromResult(attempts);
        }, CancellationToken.None);

        result.ShouldBeOfType<WriteAttempt<int>.Saved>().Value.ShouldBe(2);
        attempts.ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_WhenEverySaveConflicts_ReturnsConflictedAfterThreeAttempts()
    {
        var existingId = await StoreConversationAsync();
        var attempts = 0;

        var result = await WriteConflictRetry.RunAsync(Store, session =>
        {
            attempts++;
            session.Insert(Conversation(existingId));
            return Task.FromResult(attempts);
        }, CancellationToken.None);

        result.ShouldBeOfType<WriteAttempt<int>.Conflicted>();
        attempts.ShouldBe(WriteConflictRetry.MaxAttempts);
    }

    private async Task<string> StoreConversationAsync()
    {
        var conversation = Conversation(Ulid.NewUlid().ToString());
        await using var session = Store.LightweightSession();
        session.Insert(conversation);
        await session.SaveChangesAsync();
        return conversation.Id;
    }

    private static ConversationDocument Conversation(string id) => new()
    {
        Id = id,
        Participants = [Guid.NewGuid().ToString(), Guid.NewGuid().ToString()],
        CreatedAt = DateTimeOffset.UtcNow
    };
}
