using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Calls;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public async Task Get_WhenTurnIsNotConfigured_Returns404AndWarnsAtStartup()
    {
        var logs = new CapturedLogs();
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("Turn:Secret", "")
            .ConfigureTestServices(services => services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs]))));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(await fixture.Seed.ProfileAsync()));

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        logs.Messages.ShouldContain("TURN is not configured: voice calls are off");
    }

    [Fact]
    public void Startup_OutsideDevelopmentWithTheDevSecret_Warns()
    {
        var logs = new CapturedLogs();
        using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Turn:Secret", "socketchat-dev-turn-secret")
            .ConfigureTestServices(services => services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs]))));

        host.CreateClient().Dispose();

        logs.Messages.ShouldContain("TURN uses the development secret: set Turn__Secret and coturn's static-auth-secret");
    }

    [Theory]
    [InlineData("turn:turn.test:3478?transport=udp")]
    [InlineData("turns:TURN.TEST")]
    public void Startup_InDevelopmentWithTheDevSecretAndAPublicTurnUrl_Warns(string url)
    {
        var logs = new CapturedLogs();
        using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("Turn:Secret", "socketchat-dev-turn-secret")
            .UseSetting("Turn:TurnUrls:0", "turn:localhost:3478?transport=udp")
            .UseSetting("Turn:TurnUrls:1", url)
            .ConfigureTestServices(services => services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs]))));

        host.CreateClient().Dispose();

        logs.Messages.ShouldContain("TURN uses the development secret: set Turn__Secret and coturn's static-auth-secret");
    }

    [Theory]
    [InlineData("turn:localhost:3478?transport=udp", "turn:localhost:3478?transport=tcp")]
    [InlineData("turn:127.0.0.1:3478", "turn:[::1]:3478")]
    [InlineData("TURN:LOCALHOST", "turn:localhost")]
    public void Startup_InDevelopmentWithTheDevSecretAndLocalTurnUrls_DoesNotWarn(string first, string second)
    {
        var logs = new CapturedLogs();
        using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("Turn:Secret", "socketchat-dev-turn-secret")
            .UseSetting("Turn:TurnUrls:0", first)
            .UseSetting("Turn:TurnUrls:1", second)
            .ConfigureTestServices(services => services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs]))));

        host.CreateClient().Dispose();

        logs.Messages.ShouldNotContain("TURN uses the development secret: set Turn__Secret and coturn's static-auth-secret");
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("00:59:59")]
    [InlineData("7.00:00:01")]
    [InlineData("10675199.00:00:00")]
    public async Task Startup_WithACredentialTtlOutsideOneHourToSevenDays_Fails(string ttl)
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:CredentialTtl", ttl));

        var exception = Should.Throw<Exception>(() => host.CreateClient());

        exception.ToString().ShouldContain("Turn:CredentialTtl must be between 1 hour and 7 days.");
    }

    [Theory]
    [InlineData("01:00:00")]
    [InlineData("7.00:00:00")]
    public async Task Startup_WithACredentialTtlAtTheBounds_Starts(string ttl)
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:CredentialTtl", ttl));

        Should.NotThrow(() => host.CreateClient().Dispose());
    }

    [Fact]
    public void Options_DropBlankUrlEntries()
    {
        var options = new TurnOptions { TurnUrls = ["", " ", TestTurn.TurnUrl], StunUrls = [""] };

        options.TurnUrls.ShouldBe([TestTurn.TurnUrl]);
        options.StunUrls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_WhenTheOnlyTurnUrlIsBlank_Returns404()
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:TurnUrls:0", ""));
        using var client = await SignedInClientAsync(host);

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_WithABlankTurnUrlEntry_ServesOnlyTheRealOne()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder
            .UseSetting("Turn:TurnUrls:0", "")
            .UseSetting("Turn:TurnUrls:1", TestTurn.TurnUrl));
        using var client = await SignedInClientAsync(host);

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Urls(Turn(body)).ShouldBe([TestTurn.TurnUrl]);
    }

    [Theory]
    [InlineData("turn.test:3478")]
    [InlineData(" turn:turn.test:3478")]
    [InlineData("stun:turn.test:3478")]
    public async Task Startup_WithABadTurnUrl_Fails(string url)
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:TurnUrls:0", url));

        var exception = Should.Throw<Exception>(() => host.CreateClient());

        exception.ToString().ShouldContain("Turn:TurnUrls entries must start with turn: or turns:.");
    }

    [Fact]
    public async Task Startup_WithABadStunUrl_Fails()
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:StunUrls:0", "turn:turn.test:3478"));

        var exception = Should.Throw<Exception>(() => host.CreateClient());

        exception.ToString().ShouldContain("Turn:StunUrls entries must start with stun: or stuns:.");
    }

    [Fact]
    public async Task Startup_WithAnUppercaseScheme_Starts()
    {
        await using var host = fixture.CreateHost()
            .WithWebHostBuilder(builder => builder.UseSetting("Turn:TurnUrls:0", "TURN:turn.test:3478"));

        Should.NotThrow(() => host.CreateClient().Dispose());
    }

    [Fact]
    public void Issue_MatchesAKnownVector()
    {
        // 2027-01-01T00:00:00Z is 1798761600; base64(HMAC-SHA1("test-turn-secret", "1798761600:test")), computed outside .NET.
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var options = new TurnOptions { Secret = TestTurn.Secret, TurnUrls = [TestTurn.TurnUrl], CredentialTtl = TimeSpan.Zero };

        var turn = new TurnCredentials(Options.Create(options), time).Issue("test")!.Servers.Single();

        turn.Username.ShouldBe("1798761600:test");
        turn.Credential.ShouldBe("sZBBvmLej62kTU38UvFbkD3Ew94=");
    }

    private async Task<JsonDocument> GetOkAsync(string caller)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        var response = await client.GetAsync(Path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> SignedInClientAsync(WebApplicationFactory<Chat.Api.Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(await fixture.Seed.ProfileAsync()));
        return client;
    }

    private static JsonElement Turn(JsonDocument body) => body.RootElement.GetProperty("ice_servers")[1];

    private static string[] Urls(JsonElement server) =>
        server.GetProperty("urls").EnumerateArray().Select(url => url.GetString()!).ToArray();
}
