using System.Net;
using System.Net.Http.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Authentication;

[Collection(ChatApiCollection.Name)]
public class AuthenticationTests(ChatApiFixture fixture)
{
    private const string UserId = "test-user-1";

    private const string ConversationsPath = "/v1/chat/conversations";

    private static Task<HttpResponseMessage> StartConversationAsync(HttpClient client, string path = ConversationsPath) =>
        client.PostAsJsonAsync(path, new { recipient_id = Guid.NewGuid().ToString() });

    [Fact]
    public async Task Endpoint_WithoutAToken_Returns401()
    {
        using var client = fixture.CreateClient();

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithAValidToken_ReachesTheEndpoint()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId));

        // A recipient without a profile is 404, so a 404 means the request got past authorization.
        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Endpoint_WithoutTheChatScope_Returns403()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, scopes: ["openid"]));

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Endpoint_WithoutTheReadPermission_Returns403()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, permissions: [ChatPermissions.Write]));

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Endpoint_WithATokenForAnotherAudience_Returns401()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, audience: "identity"));

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithATokenFromAnotherIssuer_Returns401()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, issuer: "https://other.test"));

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithAnExpiredToken_Returns401()
    {
        // Ten minutes ago is past JwtBearer's default five-minute clock skew.
        using var client = fixture.CreateClient(TestTokens.Create(UserId, expires: DateTime.UtcNow.AddMinutes(-10)));

        (await StartConversationAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithATokenInTheQueryString_Returns401()
    {
        using var client = fixture.CreateClient();

        (await StartConversationAsync(client, $"{ConversationsPath}?access_token={TestTokens.Create(UserId)}"))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
