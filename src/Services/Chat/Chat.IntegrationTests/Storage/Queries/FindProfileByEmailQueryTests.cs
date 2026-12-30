using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;

namespace Chat.IntegrationTests.Storage.Queries;

[Collection(StorageCollection.Name)]
public class FindProfileByEmailQueryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Find_MatchesTheEmailIgnoringCase()
    {
        var token = Guid.NewGuid().ToString("N");
        var userId = await UpsertAsync($"Test-{token}@Test.com", emailConfirmed: true);

        var profile = await FindAsync($"test-{token}@test.com");

        profile.ShouldNotBeNull().Id.ShouldBe(userId);
    }

    [Fact]
    public async Task Find_UnverifiedEmail_ReturnsNull()
    {
        var email = NewEmail();
        await UpsertAsync(email, emailConfirmed: false);

        (await FindAsync(email)).ShouldBeNull();
    }

    [Fact]
    public async Task Find_ProfileSavedBeforeVerificationWasTracked_IsFound()
    {
        var email = NewEmail();
        var userId = await UpsertAsync(email, emailConfirmed: null);

        (await FindAsync(email)).ShouldNotBeNull().Id.ShouldBe(userId);
    }

    [Fact]
    public async Task Find_DeletedProfile_ReturnsNull()
    {
        var email = NewEmail();
        var userId = await UpsertAsync(email, emailConfirmed: true);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new DeleteUserDataCommand().Execute(
                session, new DeleteUserDataParameters(userId, 2, DateTimeOffset.UtcNow), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        (await FindAsync(email)).ShouldBeNull();
    }

    [Fact]
    public async Task Find_UnknownEmail_ReturnsNull()
    {
        (await FindAsync(NewEmail())).ShouldBeNull();
    }

    private static string NewEmail() => $"test-{Guid.NewGuid():N}@test.com";

    private async Task<string> UpsertAsync(string email, bool? emailConfirmed)
    {
        var userId = Guid.NewGuid().ToString();
        await using var session = fixture.Store.LightweightSession();
        await new UpsertProfileCommand().Execute(
            session,
            new UpsertProfileParameters(userId, "test", email, "Test", null, null, 1, emailConfirmed),
            CancellationToken.None);
        await session.SaveChangesAsync();
        return userId;
    }

    private async Task<ProfileDocument?> FindAsync(string email)
    {
        await using var query = fixture.Store.QuerySession();
        return await new FindProfileByEmailQuery().Execute(
            query, new FindProfileByEmailParameters(email), CancellationToken.None);
    }
}
