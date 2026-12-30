using Chat.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Chat.Storage.Queries;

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

    private async Task SaveAsync(string userId, string endpoint)
    {
        await using var session = fixture.Store.LightweightSession();
        new SavePushSubscriptionCommand().Execute(
            session, new SavePushSubscriptionParameters(userId, endpoint, "p256dh", "auth", At));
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
