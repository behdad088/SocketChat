using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class ListProfileVersionsQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task ReturnsEveryProfileWithVersionAndTombstoneFlag()
    {
        var liveId = Guid.NewGuid().ToString();
        var deadId = Guid.NewGuid().ToString();
        await using (var session = fixture.Store.LightweightSession())
        {
            session.Store(new ProfileDocument { Id = liveId, Username = "test", Email = "test@test.com", Version = 3 });
            await session.SaveChangesAsync();
        }
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteUserDataCommand().Execute(
                session, new DeleteUserDataParameters(deadId, 5, DateTimeOffset.UtcNow), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await using var query = fixture.Store.QuerySession();
        var versions = await new ListProfileVersionsQuery().Execute(query, CancellationToken.None);

        versions.ShouldContain(new ProfileVersion(liveId, 3, false));
        versions.ShouldContain(new ProfileVersion(deadId, 5, true));
    }
}
