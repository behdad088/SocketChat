using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using JasperFx;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class SetReadReceiptsCommandTests(PostgresFixture fixture)
{
    [Fact]
    public async Task SetReadReceipts_CreatesTheDocument()
    {
        var userId = Guid.NewGuid().ToString();

        var result = await SetAsync(userId, readReceipts: false);

        result.ShouldBeOfType<SetReadReceiptsResult.Applied>();
        var settings = await LoadAsync(userId);
        settings.ShouldNotBeNull().ReadReceipts.ShouldBeFalse();
    }

    [Fact]
    public async Task SetReadReceipts_SameValue_IsUnchanged()
    {
        var userId = Guid.NewGuid().ToString();
        await SetAsync(userId, readReceipts: false);

        var result = await SetAsync(userId, readReceipts: false);

        result.ShouldBeOfType<SetReadReceiptsResult.Unchanged>();
        (await LoadAsync(userId)).ShouldNotBeNull().Version.ShouldBe(1);
    }

    [Fact]
    public async Task SetReadReceipts_TheDefaultWithoutADocument_IsUnchanged()
    {
        var userId = Guid.NewGuid().ToString();

        var result = await SetAsync(userId, readReceipts: true);

        result.ShouldBeOfType<SetReadReceiptsResult.Unchanged>();
        (await LoadAsync(userId)).ShouldBeNull();
    }

    [Fact]
    public async Task SetReadReceipts_ChecksTheVersion()
    {
        var userId = Guid.NewGuid().ToString();
        await SetAsync(userId, readReceipts: false);
        await using var first = fixture.Store.LightweightSession();
        await using var second = fixture.Store.LightweightSession();
        await new SetReadReceiptsCommand().Execute(
            first, new SetReadReceiptsParameters(userId, true), CancellationToken.None);
        await new SetReadReceiptsCommand().Execute(
            second, new SetReadReceiptsParameters(userId, true), CancellationToken.None);

        await first.SaveChangesAsync();

        await Should.ThrowAsync<ConcurrencyException>(() => second.SaveChangesAsync());
    }

    private async Task<SetReadReceiptsResult> SetAsync(string userId, bool readReceipts)
    {
        await using var session = fixture.Store.LightweightSession();
        var result = await new SetReadReceiptsCommand().Execute(
            session, new SetReadReceiptsParameters(userId, readReceipts), CancellationToken.None);
        await session.SaveChangesAsync();
        return result;
    }

    private async Task<UserSettingsDocument?> LoadAsync(string userId)
    {
        await using var session = fixture.Store.QuerySession();
        return await session.LoadAsync<UserSettingsDocument>(userId);
    }
}
