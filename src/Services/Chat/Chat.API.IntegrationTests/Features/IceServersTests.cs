using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Calls;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class IceServersTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/calls/ice-servers";

    [Fact]
    public async Task Get_ReturnsTheStunAndTurnServers()
    {
        using var body = await GetOkAsync(await fixture.Seed.ProfileAsync());

        var servers = body.RootElement.GetProperty("ice_servers");
        servers.GetArrayLength().ShouldBe(2);
        Urls(servers[0]).ShouldBe([TestTurn.StunUrl]);
        servers[0].TryGetProperty("username", out _).ShouldBeFalse();
        servers[0].TryGetProperty("credential", out _).ShouldBeFalse();
        Urls(servers[1]).ShouldBe([TestTurn.TurnUrl]);
    }

    [Fact]
    public async Task Get_UsernameIsTheExpiryInSecondsAndTheCallerId()
    {
        var caller = await fixture.Seed.ProfileAsync();

        using var body = await GetOkAsync(caller);

        var parts = Turn(body).GetProperty("username").GetString()!.Split(':');
        parts.Length.ShouldBe(2);
        parts[1].ShouldBe(caller);
        var expiry = long.Parse(parts[0]);
        expiry.ShouldBeInRange(
            DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds() - 60,
            DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds() + 60);
        body.RootElement.GetProperty("expires_at").GetDateTimeOffset().ToUnixTimeSeconds().ShouldBe(expiry);
    }

    [Fact]
    public async Task Get_CredentialIsTheHmacSha1OfTheUsername()
    {
        using var body = await GetOkAsync(await fixture.Seed.ProfileAsync());

        var username = Turn(body).GetProperty("username").GetString()!;
        Turn(body).GetProperty("credential").GetString().ShouldBe(Convert.ToBase64String(
            HMACSHA1.HashData(Encoding.UTF8.GetBytes(TestTurn.Secret), Encoding.UTF8.GetBytes(username))));
    }

    [Fact]
    public async Task Get_WithoutATokenReturns401()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync(Path)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithoutTheWritePermission_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: [ChatPermissions.Read]));

        (await client.GetAsync(Path)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void Issue_WhenNotConfigured_ReturnsNull()
    {
        var credentials = new TurnCredentials(Options.Create(new TurnOptions()), TimeProvider.System);

        credentials.Issue("test").ShouldBeNull();
    }

    [Fact]
    public void Issue_UsesTheConfiguredTtl()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var options = new TurnOptions
        {
            Secret = TestTurn.Secret,
            TurnUrls = [TestTurn.TurnUrl],
            CredentialTtl = TimeSpan.FromHours(1)
        };

        var issued = new TurnCredentials(Options.Create(options), time).Issue("test");

        issued.ShouldNotBeNull();
        issued.ExpiresAt.ShouldBe(new DateTimeOffset(2027, 1, 1, 1, 0, 0, TimeSpan.Zero));
    }

    private async Task<JsonDocument> GetOkAsync(string caller)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        var response = await client.GetAsync(Path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Turn(JsonDocument body) => body.RootElement.GetProperty("ice_servers")[1];

    private static string[] Urls(JsonElement server) =>
        server.GetProperty("urls").EnumerateArray().Select(url => url.GetString()!).ToArray();
}
