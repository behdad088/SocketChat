using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.RateLimiting;
using Chat.Storage.Documents;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

// Every test calls as a new user, so each starts with full jars.
[Collection(ChatApiCollection.Name)]
public class RestRateLimitTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Chat.Api.Program> _host = null!;

    public Task InitializeAsync()
    {
        _host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("RateLimits:LookupMinute:Capacity", "2")
            .UseSetting("RateLimits:LookupMinute:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:NewChat:Capacity", "1")
            .UseSetting("RateLimits:NewChat:RefillEvery", "01:00:00")
            .UseSetting("RateLimits:Requests:Capacity", "5")
            .UseSetting("RateLimits:Requests:RefillEvery", "01:00:00"));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task FindUser_OverTheLookupJar_Returns429WithRetryAfter()
    {
        var email = $"test-{Guid.NewGuid():N}@test.com";
        await fixture.Seed.ProfileAsync(email: email);
        using var client = Client(await fixture.Seed.ProfileAsync());
        (await client.GetAsync($"/v1/chat/users?email={email}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync($"/v1/chat/users?email=test-{Guid.NewGuid():N}@test.com"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var refused = await client.GetAsync($"/v1/chat/users?email={email}");

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        var retryAfter = int.Parse(refused.Headers.GetValues("Retry-After").Single());
        retryAfter.ShouldBeInRange(1, 3600);
        using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(429);
    }

    [Fact]
    public async Task StartConversation_ReopeningAChat_IsFree_ANewOneIsCharged()
    {
        using var client = Client(await fixture.Seed.ProfileAsync());
        var peer = await fixture.Seed.ProfileAsync();
        var otherPeer = await fixture.Seed.ProfileAsync();

        (await StartAsync(client, peer)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await StartAsync(client, peer)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await StartAsync(client, otherPeer)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task AnyEndpoint_OverTheRequestJar_Returns429()
    {
        using var client = Client(await fixture.Seed.ProfileAsync());
        for (var i = 0; i < 5; i++)
            (await client.GetAsync("/v1/chat/channels")).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await client.GetAsync("/v1/chat/channels")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task RefusedRequest_DoesNotRunTheEndpoint()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        using var client = Client(caller);
        for (var i = 0; i < 5; i++)
            await client.GetAsync("/v1/chat/channels");

        (await StartAsync(client, peer)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        await using var session = _host.Services.GetRequiredService<IDocumentStore>().QuerySession();
        (await session.LoadAsync<UserChannelDocument>(UserChannelDocument.CreateId(caller, peer))).ShouldBeNull();
    }

    [Fact]
    public async Task TooManyRequests_SubSecondWait_SaysOneSecond()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = _host.Services,
            Response = { Body = new MemoryStream() }
        };

        await context.SendTooManyRequestsAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("1");
    }

    private HttpClient Client(string userId)
    {
        var client = _host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(userId));
        return client;
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, string recipient) =>
        client.PostAsJsonAsync("/v1/chat/conversations", new { recipient_id = recipient });
}
