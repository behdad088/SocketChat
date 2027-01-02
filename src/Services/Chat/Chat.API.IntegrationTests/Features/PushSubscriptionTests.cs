using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class PushSubscriptionTests(ChatApiFixture fixture)
{
    private const string PublicKeyPath = "/v1/chat/push/public-key";
    private const string SubscriptionsPath = "/v1/chat/push/subscriptions";

    [Fact]
    public async Task PublicKey_WhenConfigured_ReturnsIt()
    {
        using var client = fixture.CreateClient(TestTokens.Create(await fixture.Seed.ProfileAsync()));

        using var response = await client.GetAsync(PublicKeyPath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("public_key").GetString().ShouldBe(TestWebPush.PublicKey);
    }

    [Fact]
    public async Task PublicKey_WhenNotConfigured_Returns404()
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("WebPush:PublicKey", ""));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(await fixture.Seed.ProfileAsync()));

        using var response = await client.GetAsync(PublicKeyPath);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Save_StoresTheSubscription()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var endpoint = NewEndpoint();

        using var response = await SaveAsync(caller, Body(endpoint));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var stored = (await LoadAsync(endpoint)).ShouldNotBeNull();
        stored.UserId.ShouldBe(caller);
        stored.P256dh.ShouldBe("BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM");
        stored.Auth.ShouldBe("tBHItJI5svbpez7KI4CCXg");
    }

    [Theory]
    [InlineData("http endpoint")]
    [InlineData("endpoint over 2048 characters")]
    [InlineData("missing keys")]
    [InlineData("non-base64url key")]
    [InlineData("IP address endpoint")]
    [InlineData("endpoint on another port")]
    [InlineData("unknown push service")]
    public async Task Save_WithAnInvalidBody_Returns400(string invalid)
    {
        var caller = await fixture.Seed.ProfileAsync();
        object body = invalid switch
        {
            "http endpoint" => Body("http://push.test/" + Guid.NewGuid()),
            "endpoint over 2048 characters" => Body("https://push.test/" + new string('a', 2048)),
            "missing keys" => new { endpoint = NewEndpoint() },
            "IP address endpoint" => Body("https://10.255.255.1/" + Guid.NewGuid()),
            "endpoint on another port" => Body("https://push.test:8443/" + Guid.NewGuid()),
            "unknown push service" => Body("https://push.other.test/" + Guid.NewGuid()),
            _ => Body(NewEndpoint(), auth: "not+base64/")
        };

        using var response = await SaveAsync(caller, body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Save_ToAHostUnderAKnownPushService_StoresIt()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var endpoint = $"https://eu.push.test/{Guid.NewGuid():N}";

        using var response = await SaveAsync(caller, Body(endpoint));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Delete_RemovesOnlyTheCallersSubscription()
    {
        var owner = await fixture.Seed.ProfileAsync();
        var other = await fixture.Seed.ProfileAsync();
        var endpoint = NewEndpoint();
        (await SaveAsync(owner, Body(endpoint))).Dispose();

        using (var response = await DeleteAsync(other, endpoint))
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await LoadAsync(endpoint)).ShouldNotBeNull();

        using (var response = await DeleteAsync(owner, endpoint))
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await LoadAsync(endpoint)).ShouldBeNull();
    }

    [Fact]
    public async Task Save_ByADeletedUser_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await fixture.Seed.DeleteProfileAsync(caller);
        var endpoint = NewEndpoint();

        using var response = await SaveAsync(caller, Body(endpoint));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await LoadAsync(endpoint)).ShouldBeNull();
    }

    [Fact]
    public async Task Delete_ByADeletedUser_StillRemoves()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var endpoint = NewEndpoint();
        await fixture.Seed.DeleteProfileAsync(caller);
        await StoreAsync(caller, endpoint);

        using var response = await DeleteAsync(caller, endpoint);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await LoadAsync(endpoint)).ShouldBeNull();
    }

    [Fact]
    public async Task Save_WhenTheAccountIsDeletedDuringTheSave_LeavesNoSubscription()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var endpoint = NewEndpoint();
        await using var host = HostWith(services => services.AddSingleton<SavePushSubscription>(provider =>
        {
            var save = provider.GetRequiredService<SavePushSubscriptionCommand>().Execute;
            return async (session, parameters, ct) =>
            {
                await fixture.Seed.DeleteProfileAsync(caller);
                await save(session, parameters, ct);
            };
        }));

        using var response = await SaveAsync(host, caller, Body(endpoint));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await LoadAsync(endpoint)).ShouldBeNull();
    }

    [Fact]
    public async Task Save_WhenTheTrimFails_StillAnswersNoContent()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var endpoint = NewEndpoint();
        await using var host = HostWith(services => services.AddSingleton<TrimPushSubscriptions>(
            (_, _, _) => throw new InvalidOperationException("The trim failed")));

        using var response = await SaveAsync(host, caller, Body(endpoint));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await LoadAsync(endpoint)).ShouldNotBeNull();
    }

    private static string NewEndpoint() => $"https://push.test/{Guid.NewGuid():N}";

    private static object Body(string endpoint, string auth = "tBHItJI5svbpez7KI4CCXg") => new
    {
        endpoint,
        keys = new
        {
            p256dh = "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM",
            auth
        }
    };

    private WebApplicationFactory<Chat.Api.Program> HostWith(Action<IServiceCollection> configure) =>
        fixture.CreateHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(configure));

    private static async Task<HttpResponseMessage> SaveAsync(
        WebApplicationFactory<Chat.Api.Program> host, string caller, object body)
    {
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(caller));
        return await client.PutAsJsonAsync(SubscriptionsPath, body);
    }

    private async Task<HttpResponseMessage> SaveAsync(string caller, object body)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        return await client.PutAsJsonAsync(SubscriptionsPath, body);
    }

    private async Task<HttpResponseMessage> DeleteAsync(string caller, string endpoint)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        using var request = new HttpRequestMessage(HttpMethod.Delete, SubscriptionsPath)
        {
            Content = JsonContent.Create(new { endpoint })
        };
        return await client.SendAsync(request);
    }

    private async Task StoreAsync(string userId, string endpoint)
    {
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
        session.Store(new PushSubscriptionDocument
        {
            Id = PushSubscriptionDocument.CreateId(endpoint),
            UserId = userId,
            Endpoint = endpoint,
            P256dh = "p256dh",
            Auth = "auth",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await session.SaveChangesAsync();
    }

    private async Task<PushSubscriptionDocument?> LoadAsync(string endpoint)
    {
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        return await session.LoadAsync<PushSubscriptionDocument>(PushSubscriptionDocument.CreateId(endpoint));
    }
}
