using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class GetConversationTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Get_ReturnsTheCallersChannel()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync("Test", "Peer");
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        await fixture.Seed.MessageAsync(conversationId, peer);

        using var body = await GetOkAsync(caller, conversationId);

        using var client = fixture.CreateClient(TestTokens.Create(caller));
        using var list = JsonDocument.Parse(await client.GetStringAsync("/v1/chat/channels"));
        var item = list.RootElement.GetProperty("items").EnumerateArray()
            .Single(channel => channel.GetProperty("conversation_id").GetString() == conversationId);
        body.RootElement.GetRawText().ShouldBe(item.GetRawText());
    }

    [Fact]
    public async Task Get_ConversationWithoutMessages_IsReturned()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);

        using var body = await GetOkAsync(caller, conversationId);

        body.RootElement.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        body.RootElement.GetProperty("peer").GetProperty("user_id").GetString().ShouldBe(peer);
        body.RootElement.GetProperty("last_message_id").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Get_ShowsPresenceAndPeerReadPosition()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        var messageId = await fixture.Seed.MessageAsync(conversationId, caller);
        await fixture.Seed.MarkReadAsync(peer, caller, messageId);
        await using var peerConnection = await fixture.ConnectUserAsync(peer);

        using var body = await GetOkAsync(caller, conversationId);

        body.RootElement.GetProperty("peer").GetProperty("is_online").GetBoolean().ShouldBeTrue();
        body.RootElement.GetProperty("peer_last_read_message_id").GetString().ShouldBe(messageId);
    }

    [Fact]
    public async Task Get_NotAParticipant_Returns404()
    {
        var conversationId = await fixture.Seed.ConversationAsync(
            await fixture.Seed.ProfileAsync(), await fixture.Seed.ProfileAsync());

        (await GetAsync(await fixture.Seed.ProfileAsync(), conversationId)).StatusCode
            .ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_Unknown_Returns404()
    {
        (await GetAsync(await fixture.Seed.ProfileAsync(), Ulid.NewUlid().ToString())).StatusCode
            .ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_MalformedId_Returns400()
    {
        (await GetAsync(await fixture.Seed.ProfileAsync(), "not-a-conversation")).StatusCode
            .ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_WhenPresenceFails_Returns503()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        fixture.Faults.FailPresence(peer);

        (await GetAsync(caller, conversationId)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Get_WithoutToken_Returns401()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync($"/v1/chat/conversations/{Ulid.NewUlid()}")).StatusCode
            .ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithoutTheReadPermission_Returns403()
    {
        (await GetAsync(await fixture.Seed.ProfileAsync(), Ulid.NewUlid().ToString(), [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<HttpResponseMessage> GetAsync(
        string caller, string conversationId, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.GetAsync($"/v1/chat/conversations/{conversationId}");
    }

    private async Task<JsonDocument> GetOkAsync(string caller, string conversationId)
    {
        var response = await GetAsync(caller, conversationId);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
