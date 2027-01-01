using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class PushSubscriptionCommandTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Save_NewEndpoint_Stores()
    {
        var userId = Guid.NewGuid().ToString();
        var endpoint = NewEndpoint();

        await SaveAsync(userId, endpoint);

        var stored = (await LoadAsync(endpoint)).ShouldNotBeNull();
        stored.Id.ShouldBe(PushSubscriptionDocument.CreateId(endpoint));
        stored.UserId.ShouldBe(userId);
        stored.Endpoint.ShouldBe(endpoint);
        stored.P256dh.ShouldBe("p256dh");
        stored.Auth.ShouldBe("auth");
        stored.CreatedAt.ShouldBe(At);
    }

    [Fact]
    public async Task Save_EndpointOfAnotherUser_MovesIt()
    {
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        var endpoint = NewEndpoint();
        await SaveAsync(first, endpoint);

        await SaveAsync(second, endpoint);

        (await LoadAsync(endpoint)).ShouldNotBeNull().UserId.ShouldBe(second);
        (await ListAsync(first)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Save_BeyondTenSubscriptions_DropsTheOldest()
    {
        var userId = Guid.NewGuid().ToString();
        var endpoints = Enumerable.Range(0, 11).Select(_ => NewEndpoint()).ToList();

        for (var index = 0; index < endpoints.Count; index++)
            await SaveAsync(userId, endpoints[index], At.AddMinutes(index));

        (await ListAsync(userId)).Select(subscription => subscription.Endpoint)
            .ShouldBe(endpoints.Skip(1), ignoreOrder: true);
    }

    [Fact]
    public async Task Save_TwoInterleaved_ThenTrim_KeepsTheNewestTen()
    {
        var userId = Guid.NewGuid().ToString();
        var seeded = Enumerable.Range(0, 10).Select(_ => NewEndpoint()).ToList();
        for (var index = 0; index < seeded.Count; index++)
            await SaveAsync(userId, seeded[index], At.AddMinutes(index));
        var (first, second) = (NewEndpoint(), NewEndpoint());

        await using (var firstSession = fixture.Store.LightweightSession())
        await using (var secondSession = fixture.Store.LightweightSession())
        {
            await StoreAsync(firstSession, userId, first, At.AddMinutes(11));
            await StoreAsync(secondSession, userId, second, At.AddMinutes(12));
            await firstSession.SaveChangesAsync();
            await secondSession.SaveChangesAsync();
        }

        await TrimAsync(userId);
        await TrimAsync(userId);

        (await ListAsync(userId)).Select(subscription => subscription.Endpoint)
            .ShouldBe(seeded.Skip(2).Append(first).Append(second), ignoreOrder: true);
    }

    [Fact]
    public async Task Trim_TwoUsersInterleaved_KeepsEachUsersNewestTen()
    {
        var users = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var endpoints = users.ToDictionary(user => user, _ => Enumerable.Range(0, 11).Select(_ => NewEndpoint()).ToList());
        for (var index = 0; index < 11; index++)
            foreach (var user in users)
            {
                await using var session = fixture.Store.LightweightSession();
                await StoreAsync(session, user, endpoints[user][index], At.AddMinutes(index));
                await session.SaveChangesAsync();
            }

        foreach (var user in users)
            await TrimAsync(user);

        foreach (var user in users)
            (await ListAsync(user)).Select(subscription => subscription.Endpoint)
                .ShouldBe(endpoints[user].Skip(1), ignoreOrder: true);
    }

    [Fact]
    public async Task Trim_WhenTheOldestIsSavedAgainBeforeItCommits_KeepsIt()
    {
        var userId = Guid.NewGuid().ToString();
        // Sub-microsecond ticks must still match what the trim read.
        var endpoints = Enumerable.Range(0, 11).Select(_ => NewEndpoint()).ToList();
        for (var index = 0; index < endpoints.Count; index++)
        {
            await using var session = fixture.Store.LightweightSession();
            await StoreAsync(session, userId, endpoints[index], At.AddMinutes(index).AddTicks(7));
            await session.SaveChangesAsync();
        }

        await using (var trim = fixture.Store.LightweightSession())
        {
            await new TrimPushSubscriptionsCommand().Execute(trim, userId, CancellationToken.None);
            await using (var again = fixture.Store.LightweightSession())
            {
                await StoreAsync(again, userId, endpoints[0], At.AddMinutes(20));
                await again.SaveChangesAsync();
            }

            await trim.SaveChangesAsync();
        }

        await TrimAsync(userId);

        (await ListAsync(userId)).Select(subscription => subscription.Endpoint)
            .ShouldBe(endpoints.Skip(2).Prepend(endpoints[0]), ignoreOrder: true);
    }

    [Fact]
    public async Task Save_AnExistingEndpointAgain_KeepsIt()
    {
        var userId = Guid.NewGuid().ToString();
        var endpoints = Enumerable.Range(0, 10).Select(_ => NewEndpoint()).ToList();
        for (var index = 0; index < endpoints.Count; index++)
            await SaveAsync(userId, endpoints[index], At.AddMinutes(index));

        await SaveAsync(userId, endpoints[0], At.AddMinutes(10));
        var eleventh = NewEndpoint();
        await SaveAsync(userId, eleventh, At.AddMinutes(11));

        // The first endpoint was saved again at minute 10, so the second one is now the oldest.
        (await ListAsync(userId)).Select(subscription => subscription.Endpoint)
            .ShouldBe(endpoints.Where((_, index) => index != 1).Append(eleventh), ignoreOrder: true);
    }

    [Fact]
    public async Task Save_DoesNotEvictAnotherUsersSubscriptions()
    {
        var first = Guid.NewGuid().ToString();
        for (var index = 0; index < 10; index++)
            await SaveAsync(first, NewEndpoint(), At.AddMinutes(index));

        await SaveAsync(Guid.NewGuid().ToString(), NewEndpoint(), At.AddMinutes(20));

        (await ListAsync(first)).Count.ShouldBe(10);
    }

    [Fact]
    public async Task Delete_OtherUsersEndpoint_KeepsIt()
    {
        var owner = Guid.NewGuid().ToString();
        var endpoint = NewEndpoint();
        await SaveAsync(owner, endpoint);

        await DeleteAsync(endpoint, Guid.NewGuid().ToString());

        (await LoadAsync(endpoint)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Delete_OwnEndpoint_RemovesIt()
    {
        var owner = Guid.NewGuid().ToString();
        var endpoint = NewEndpoint();
        await SaveAsync(owner, endpoint);

        await DeleteAsync(endpoint, owner);

        (await LoadAsync(endpoint)).ShouldBeNull();
    }

    [Fact]
    public async Task List_ReturnsOnlyTheUsersSubscriptions()
    {
        var userId = Guid.NewGuid().ToString();
        var first = NewEndpoint();
        var second = NewEndpoint();
        await SaveAsync(userId, first);
        await SaveAsync(userId, second);
        await SaveAsync(Guid.NewGuid().ToString(), NewEndpoint());

        var subscriptions = await ListAsync(userId);

        subscriptions.Select(subscription => subscription.Endpoint).ShouldBe([first, second], ignoreOrder: true);
    }

    private static string NewEndpoint() => $"https://push.test/{Guid.NewGuid():N}";

    private Task SaveAsync(string userId, string endpoint) => SaveAsync(userId, endpoint, At);

    private async Task SaveAsync(string userId, string endpoint, DateTimeOffset at)
    {
        await using (var session = fixture.Store.LightweightSession())
        {
            await StoreAsync(session, userId, endpoint, at);
            await session.SaveChangesAsync();
        }

        await TrimAsync(userId);
    }

    private static Task StoreAsync(IDocumentSession session, string userId, string endpoint, DateTimeOffset at) =>
        new SavePushSubscriptionCommand().Execute(
            session, new SavePushSubscriptionParameters(userId, endpoint, "p256dh", "auth", at), CancellationToken.None);

    private async Task TrimAsync(string userId)
    {
        await using var session = fixture.Store.LightweightSession();
        await new TrimPushSubscriptionsCommand().Execute(session, userId, CancellationToken.None);
        await session.SaveChangesAsync();
    }

    private async Task DeleteAsync(string endpoint, string? userId)
    {
        await using var session = fixture.Store.LightweightSession();
        new DeletePushSubscriptionCommand().Execute(session, new DeletePushSubscriptionParameters(endpoint, userId));
        await session.SaveChangesAsync();
    }

    private async Task<PushSubscriptionDocument?> LoadAsync(string endpoint)
    {
        await using var session = fixture.Store.QuerySession();
        return await session.LoadAsync<PushSubscriptionDocument>(PushSubscriptionDocument.CreateId(endpoint));
    }

    private async Task<IReadOnlyList<PushSubscriptionDocument>> ListAsync(string userId)
    {
        await using var session = fixture.Store.QuerySession();
        return await new ListPushSubscriptionsQuery().Execute(
            session, new ListPushSubscriptionsParameters(userId), CancellationToken.None);
    }
}
