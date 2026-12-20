using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class GetMessageTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Get_ReturnsTheMessage()
    {
        var (caller, peer, conversationId, messageId) = await MessageAsync();

        var response = await GetAsync(caller, messageId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("id").GetString().ShouldBe(messageId);
        body.RootElement.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        body.RootElement.GetProperty("sender_id").GetString().ShouldBe(peer);
        body.RootElement.GetProperty("content").GetString().ShouldBe("test");
    }

    [Fact]
    public async Task Get_WithAnUnknownId_Returns404()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await GetAsync(caller, Ulid.NewUlid().ToString())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_InAConversationYouAreNotIn_Returns404()
    {
        var (_, _, _, messageId) = await MessageAsync();
        var outsider = await fixture.Seed.ProfileAsync();

        (await GetAsync(outsider, messageId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_WithALowercaseId_Returns400()
    {
        var (caller, _, _, messageId) = await MessageAsync();

        (await GetAsync(caller, messageId.ToLowerInvariant())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_WithoutTheReadPermission_Returns403()
    {
        var (caller, _, _, messageId) = await MessageAsync();

        (await GetAsync(caller, messageId, [ChatPermissions.Write])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<(string Caller, string Peer, string ConversationId, string MessageId)> MessageAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        return (caller, peer, conversationId, await fixture.Seed.MessageAsync(conversationId, peer));
    }

    private async Task<HttpResponseMessage> GetAsync(string caller, string messageId, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.GetAsync($"/v1/chat/messages/{messageId}");
    }
}
