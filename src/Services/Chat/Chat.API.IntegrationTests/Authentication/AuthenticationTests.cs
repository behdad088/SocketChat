using System.Net;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Authentication;

[Collection(ChatApiCollection.Name)]
public class AuthenticationTests(ChatApiFixture fixture)
{
    private const string UserId = "test-user-1";

    private static string ConversationPath => $"/v1/chat/conversation/{Guid.NewGuid()}";

    [Fact]
    public async Task Endpoint_WithoutAToken_Returns401()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithAValidToken_ReachesTheEndpoint()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId));

        // The conversation endpoint is still a stub that answers 404.
        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Endpoint_WithoutTheChatScope_Returns403()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, scopes: ["openid"]));

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Endpoint_WithoutTheReadPermission_Returns403()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, permissions: [ChatPermissions.Write]));

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Endpoint_WithATokenForAnotherAudience_Returns401()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, audience: "identity"));

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithATokenFromAnotherIssuer_Returns401()
    {
        using var client = fixture.CreateClient(TestTokens.Create(UserId, issuer: "https://other.test"));

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithAnExpiredToken_Returns401()
    {
        // Ten minutes ago is past JwtBearer's default five-minute clock skew.
        using var client = fixture.CreateClient(TestTokens.Create(UserId, expires: DateTime.UtcNow.AddMinutes(-10)));

        (await client.GetAsync(ConversationPath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_WithATokenInTheQueryString_Returns401()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync($"{ConversationPath}?access_token={TestTokens.Create(UserId)}"))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
