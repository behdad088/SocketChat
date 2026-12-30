using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Queries;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class GetUserSettingsQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task GetUserSettings_ReturnsOnlyStoredUsers()
    {
        var stored = Guid.NewGuid().ToString();
        var missing = Guid.NewGuid().ToString();
        await using (var session = fixture.Store.LightweightSession())
        {
            await new SetReadReceiptsCommand().Execute(
                session, new SetReadReceiptsParameters(stored, false), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await using var query = fixture.Store.QuerySession();
        var settings = await new GetUserSettingsQuery().Execute(
            query, new GetUserSettingsParameters([stored, missing]), CancellationToken.None);

        settings.Keys.ShouldBe([stored]);
        settings[stored].ReadReceipts.ShouldBeFalse();
    }
}
