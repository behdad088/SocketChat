using Chat.EventProcessor.IntegrationTests.Infrastructure;
using Chat.EventProcessor.ProfileSync;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.EventProcessor.IntegrationTests.ProfileSync;

[Collection(ProfileSyncCollection.Name)]
public class ProfileSyncRoundTests(EventProcessorFixture fixture) : IAsyncLifetime
{
    private IProfileSyncRound Round => fixture.Factory.Services.GetRequiredService<IProfileSyncRound>();

    public async Task InitializeAsync()
    {
        await fixture.ResetProfilesAsync();
        fixture.IdentityUsers.Reset();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CreatesProfilesMissingFromChat()
    {
        var user = Record(version: 0);
        fixture.IdentityUsers.Add(user);

        var result = await Round.RunAsync(CancellationToken.None);

        var profile = await fixture.LoadProfileAsync(user.Id);
        profile.ShouldNotBeNull();
        profile.Email.ShouldBe("test@test.com");
        profile.Username.ShouldBe("test.user");
        profile.Firstname.ShouldBe("Test");
        profile.Lastname.ShouldBe("User");
        profile.EmailConfirmed.ShouldBe(true);
        profile.Version.ShouldBe(0);
        result.Created.ShouldBe(1);
    }

    [Fact]
    public async Task ReadsEveryPage()
    {
        fixture.IdentityUsers.PageSize = 2;
        var users = Enumerable.Range(0, 5).Select(_ => Record()).ToList();
        users.ForEach(fixture.IdentityUsers.Add);

        await Round.RunAsync(CancellationToken.None);

        foreach (var user in users)
            (await fixture.LoadProfileAsync(user.Id)).ShouldNotBeNull();
    }

    [Fact]
    public async Task UpdatesStaleProfiles()
    {
        var id = Guid.NewGuid().ToString();
        await fixture.StoreProfileAsync(Live(id, version: 1));
        fixture.IdentityUsers.Add(Record(id, version: 3, name: "Updated"));

        var result = await Round.RunAsync(CancellationToken.None);

        var profile = await fixture.LoadProfileAsync(id);
        profile!.Firstname.ShouldBe("Updated");
        profile.Version.ShouldBe(3);
        result.Updated.ShouldBe(1);
    }

    [Fact]
    public async Task WritesNothingWhenInSync()
    {
        var id = Guid.NewGuid().ToString();
        await fixture.StoreProfileAsync(Live(id, version: 2));
        fixture.IdentityUsers.Add(Record(id, version: 2));

        var result = await Round.RunAsync(CancellationToken.None);

        result.ShouldBe(new ProfileSyncResult(0, 0, 0, 0, 0, false));
        fixture.IdentityUsers.QueriedIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task ErasesProfilesIdentityNoLongerHas()
    {
        var ids = await StoreLiveProfilesAsync(20);
        foreach (var id in ids.Skip(1))
            fixture.IdentityUsers.Add(Record(id, version: 1));

        var result = await Round.RunAsync(CancellationToken.None);

        var erased = await fixture.LoadProfileAsync(ids[0]);
        erased!.IsDeleted.ShouldBeTrue();
        erased.Email.ShouldBeEmpty();
        erased.Version.ShouldBe(int.MaxValue);
        result.Erased.ShouldBe(1);
    }

    [Fact]
    public async Task ErasesFewProfilesBelowTheMinimum()
    {
        var ids = await StoreLiveProfilesAsync(3);

        var result = await Round.RunAsync(CancellationToken.None);

        foreach (var id in ids)
            (await fixture.LoadProfileAsync(id))!.IsDeleted.ShouldBeTrue();
        result.Erased.ShouldBe(3);
    }

    [Fact]
    public async Task EraseGuardRefusesMassErasureButStillUpserts()
    {
        var ids = await StoreLiveProfilesAsync(20);
        foreach (var id in ids.Take(5))
            fixture.IdentityUsers.Add(Record(id, version: 1));
        var newUser = Record();
        fixture.IdentityUsers.Add(newUser);

        var result = await Round.RunAsync(CancellationToken.None);

        foreach (var id in ids)
            (await fixture.LoadProfileAsync(id))!.IsDeleted.ShouldBeFalse();
        (await fixture.LoadProfileAsync(newUser.Id)).ShouldNotBeNull();
        result.EraseGuardTripped.ShouldBeTrue();
        result.Erased.ShouldBe(0);
    }

    [Fact]
    public async Task IgnoresTombstones()
    {
        var id = Guid.NewGuid().ToString();
        await EraseAsync(id, version: 4);

        var result = await Round.RunAsync(CancellationToken.None);

        result.Erased.ShouldBe(0);
        (await fixture.LoadProfileAsync(id))!.Version.ShouldBe(4);
    }

    [Fact]
    public async Task ReportsIdsItCannotRepair()
    {
        var tombstoned = Guid.NewGuid().ToString();
        await EraseAsync(tombstoned, version: 4);
        fixture.IdentityUsers.Add(Record(tombstoned, version: 0));
        var ahead = Guid.NewGuid().ToString();
        await fixture.StoreProfileAsync(Live(ahead, version: 5));
        fixture.IdentityUsers.Add(Record(ahead, version: 2, name: "Older"));

        var result = await Round.RunAsync(CancellationToken.None);

        result.Diverged.ShouldBe(2);
        (await fixture.LoadProfileAsync(tombstoned))!.IsDeleted.ShouldBeTrue();
        (await fixture.LoadProfileAsync(ahead))!.Firstname.ShouldBe("Test");
        fixture.IdentityUsers.QueriedIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListFailureWritesNothing()
    {
        fixture.IdentityUsers.PageSize = 1;
        fixture.IdentityUsers.FailOnPage = 2;
        var first = Record();
        var second = Record();
        fixture.IdentityUsers.Add(first);
        fixture.IdentityUsers.Add(second);

        await Should.ThrowAsync<HttpRequestException>(() => Round.RunAsync(CancellationToken.None));

        (await fixture.LoadProfileAsync(first.Id)).ShouldBeNull();
        (await fixture.LoadProfileAsync(second.Id)).ShouldBeNull();
    }

    [Fact]
    public async Task SkipsIdsTheQueryNoLongerReturns()
    {
        var user = Record();
        fixture.IdentityUsers.Add(user);
        fixture.IdentityUsers.HideFromQuery(user.Id);

        var result = await Round.RunAsync(CancellationToken.None);

        (await fixture.LoadProfileAsync(user.Id)).ShouldBeNull();
        result.ShouldBe(new ProfileSyncResult(0, 0, 0, 0, 0, false));
    }

    [Fact]
    public async Task DoesNotEraseAProfileWrittenDuringTheRound()
    {
        var id = Guid.NewGuid().ToString();
        fixture.IdentityUsers.OnListStarted = () => fixture.StoreProfileAsync(Live(id, version: 0));

        await Round.RunAsync(CancellationToken.None);

        (await fixture.LoadProfileAsync(id))!.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task LateUpdateCannotResurrectAnErasedProfile()
    {
        var user = UserEventData.New(version: 4);
        await fixture.StoreProfileAsync(Live(user.Id, version: 4));
        await Round.RunAsync(CancellationToken.None);

        await fixture.Consumed.WaitAsync(
            await fixture.Identity.PublishUserUpdatedAsync(user with { Version = 6 }));

        var profile = await fixture.LoadProfileAsync(user.Id);
        profile!.IsDeleted.ShouldBeTrue();
        profile.Email.ShouldBeEmpty();
    }

    [Fact]
    public async Task OneFailingUserDoesNotStopTheOthers()
    {
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        await fixture.StoreProfileAsync(Live(first, version: 1));
        await fixture.StoreProfileAsync(Live(second, version: 1));
        fixture.IdentityUsers.Add(Record(first, version: 2, name: "Updated"));
        fixture.IdentityUsers.Add(Record(second, version: 2, name: "Updated"));
        fixture.Conflicts.BeforeNextSave(first, async store =>
        {
            await using var session = store.LightweightSession();
            new SetLastOnlineCommand().Execute(session, new SetLastOnlineParameters(first, DateTimeOffset.UtcNow));
            await session.SaveChangesAsync();
        });

        var result = await Round.RunAsync(CancellationToken.None);

        (await fixture.LoadProfileAsync(second))!.Firstname.ShouldBe("Updated");
        result.Failed.ShouldBe(1);
        result.Updated.ShouldBe(1);
    }

    private static IdentityUserRecord Record(string? id = null, int version = 1, string name = "Test") => new(
        id ?? Guid.NewGuid().ToString(),
        "test@test.com",
        "test.user",
        name,
        "User",
        "https://test.com/test.png",
        true,
        version);

    private static ProfileDocument Live(string id, int version) => new()
    {
        Id = id,
        Username = "test.user",
        Email = "test@test.com",
        Firstname = "Test",
        Version = version
    };

    private async Task<List<string>> StoreLiveProfilesAsync(int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var id in ids)
            await fixture.StoreProfileAsync(Live(id, version: 1));
        return ids;
    }

    private async Task EraseAsync(string id, int version)
    {
        await using var session = fixture.Factory.Services.GetRequiredService<Marten.IDocumentStore>().LightweightSession();
        await new DeleteUserDataCommand().Execute(
            session, new DeleteUserDataParameters(id, version, DateTimeOffset.UtcNow), CancellationToken.None);
        await session.SaveChangesAsync();
    }
}
