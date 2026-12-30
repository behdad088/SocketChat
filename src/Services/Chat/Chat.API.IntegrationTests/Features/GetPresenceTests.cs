using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class GetPresenceTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/presence";

    [Fact]
    public async Task GetPresence_ReturnsPeersOnly()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await PeerAsync(caller);
        var stranger = await fixture.Seed.ProfileAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        await using var strangerConnection = await fixture.ConnectUserAsync(stranger);

        using var body = await GetPresenceAsync(caller, peer, stranger);

        var user = Users(body).ShouldHaveSingleItem();
        user.GetProperty("user_id").GetString().ShouldBe(peer);
        user.GetProperty("is_online").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task GetPresence_ForADeletedPeer_IsOfflineWithoutLastOnline()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await PeerAsync(caller);
        await fixture.Seed.SetLastOnlineAsync(peer, DateTimeOffset.UtcNow);
        await fixture.Seed.DeleteProfileAsync(peer);

        using var body = await GetPresenceAsync(caller, peer);

        var user = Users(body).ShouldHaveSingleItem();
        user.GetProperty("user_id").GetString().ShouldBe(peer);
        user.GetProperty("is_online").GetBoolean().ShouldBeFalse();
        user.GetProperty("last_online").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("101 ids")]
    [InlineData("a duplicate")]
    [InlineData("an uppercase id")]
    [InlineData("a malformed id")]
    public async Task GetPresence_WithAnInvalidQuery_Returns400(string query)
    {
        var caller = await fixture.Seed.ProfileAsync();
        var id = Guid.NewGuid().ToString();
        string[] ids = query switch
        {
            "none" => [],
            "101 ids" => Enumerable.Range(0, 101).Select(_ => Guid.NewGuid().ToString()).ToArray(),
            "a duplicate" => [id, id],
            "an uppercase id" => [id.ToUpperInvariant()],
            _ => ["not-a-user-id"]
        };

        (await GetAsync(caller, ids)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetPresence_WithoutTheReadPermission_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await GetAsync(caller, [Guid.NewGuid().ToString()], [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetPresence_WhenPresenceFails_Returns503()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await PeerAsync(caller);
        fixture.Faults.FailPresence(peer);

        (await GetAsync(caller, [peer])).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    private async Task<string> PeerAsync(string caller)
    {
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        await fixture.Seed.MessageAsync(conversationId, peer);
        return peer;
    }

    private async Task<HttpResponseMessage> GetAsync(string caller, string[] userIds, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        var query = string.Join('&', userIds.Select(userId => $"user_id={userId}"));
        return await client.GetAsync(query.Length == 0 ? Path : $"{Path}?{query}");
    }

    private async Task<JsonDocument> GetPresenceAsync(string caller, params string[] userIds)
    {
        var response = await GetAsync(caller, userIds);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement[] Users(JsonDocument body) =>
        body.RootElement.GetProperty("users").EnumerateArray().ToArray();
}
