using System.Net;
using System.Text;
using System.Text.Json;
using Chat.EventProcessor.ProfileSync;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.IntegrationTests.ProfileSync;

public class IdentityUsersClientTests
{
    private static readonly Uri BaseAddress = new("https://identity.test/");

    [Fact]
    public async Task SendsTheClientCredentialsTokenAsBearer()
    {
        var identity = new StubIdentity();
        var client = Client(identity);

        await client.ListAsync(null, CancellationToken.None);

        var tokenRequest = identity.Requests.Single(r => r.Path == "/connect/token");
        tokenRequest.Method.ShouldBe(HttpMethod.Post);
        tokenRequest.Body.ShouldContain("grant_type=client_credentials");
        tokenRequest.Body.ShouldContain("scope=identity.users.read");
        tokenRequest.Body.ShouldContain("client_id=chat-profile-sync");
        tokenRequest.Body.ShouldContain("client_secret=test-secret");
        identity.Requests.Single(r => r.Path == "/api/internal/users").Authorization.ShouldBe("Bearer token-1");
    }

    [Fact]
    public async Task ReusesTheTokenUntilItNearlyExpires()
    {
        var identity = new StubIdentity();
        var client = Client(identity);

        await client.ListAsync(null, CancellationToken.None);
        await client.ListAsync(null, CancellationToken.None);

        identity.Requests.Count(r => r.Path == "/connect/token").ShouldBe(1);
    }

    [Fact]
    public async Task RenewsTheTokenWhenIdentityRejectsIt()
    {
        var identity = new StubIdentity { RejectedTokens = { "token-1" } };
        var client = Client(identity);

        var page = await client.ListAsync(null, CancellationToken.None);

        page.Users.ShouldBeEmpty();
        identity.Requests.Count(r => r.Path == "/connect/token").ShouldBe(2);
        identity.Requests.Where(r => r.Path == "/api/internal/users").Select(r => r.Authorization)
            .ShouldBe(["Bearer token-1", "Bearer token-2"]);
    }

    [Fact]
    public async Task ListParsesNextAndUsers()
    {
        var identity = new StubIdentity
        {
            ListBody = """{ "users": [{ "id": "a", "version": 3 }], "next": "a" }"""
        };

        var page = await Client(identity).ListAsync("0", CancellationToken.None);

        page.Users.ShouldBe([new IdentityUserVersion("a", 3)]);
        page.Next.ShouldBe("a");
        identity.Requests.Single(r => r.Path == "/api/internal/users").Query.ShouldContain("after=0");
    }

    [Fact]
    public async Task QueryPostsIds()
    {
        var identity = new StubIdentity
        {
            QueryBody = """
                [{ "id": "a", "email": "test@test.com", "username": "test", "name": "Test", "last_name": "User",
                   "profile_picture": "", "email_confirmed": true, "version": 2 }]
                """
        };

        var records = await Client(identity).QueryAsync(["a"], CancellationToken.None);

        records.ShouldBe([new IdentityUserRecord("a", "test@test.com", "test", "Test", "User", "", true, 2)]);
        var request = identity.Requests.Single(r => r.Path == "/api/internal/users/query");
        request.Method.ShouldBe(HttpMethod.Post);
        JsonDocument.Parse(request.Body).RootElement.GetProperty("ids")[0].GetString().ShouldBe("a");
    }

    [Fact]
    public async Task NonSuccessStatusThrows()
    {
        var identity = new StubIdentity { ListStatus = HttpStatusCode.InternalServerError };

        await Should.ThrowAsync<HttpRequestException>(() => Client(identity).ListAsync(null, CancellationToken.None));
    }

    private static IdentityUsersClient Client(StubIdentity identity)
    {
        var options = Options.Create(new ProfileSyncOptions
        {
            IdentityBaseAddress = BaseAddress,
            ClientSecret = "test-secret"
        });
        var tokens = new IdentityAccessTokens(
            new StubHttpClientFactory(identity), options, TimeProvider.System);
        var http = new HttpClient(new IdentityTokenHandler(tokens) { InnerHandler = identity })
        {
            BaseAddress = BaseAddress
        };
        return new IdentityUsersClient(http);
    }

    private sealed record RecordedRequest(
        HttpMethod Method, string Path, string Query, string Body, string? Authorization);

    private sealed class StubIdentity : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        public string ListBody { get; init; } = """{ "users": [], "next": null }""";

        public string QueryBody { get; init; } = "[]";

        public HttpStatusCode ListStatus { get; init; } = HttpStatusCode.OK;

        public HashSet<string> RejectedTokens { get; } = [];

        private int _tokensIssued;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri!.AbsolutePath,
                request.RequestUri.Query,
                body,
                request.Headers.Authorization?.ToString()));

            if (RejectedTokens.Contains(request.Headers.Authorization?.Parameter ?? string.Empty))
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);

            return request.RequestUri.AbsolutePath switch
            {
                "/connect/token" => Json(HttpStatusCode.OK,
                    $$"""{ "access_token": "token-{{++_tokensIssued}}", "expires_in": 3600, "token_type": "Bearer" }"""),
                "/api/internal/users" => Json(ListStatus, ListBody),
                "/api/internal/users/query" => Json(HttpStatusCode.OK, QueryBody),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = BaseAddress };
    }
}
