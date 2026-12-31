using System.Net;
using System.Net.Http.Json;
using Chat.API.IntegrationTests.Infrastructure;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class RequestIdTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task SetChannelPreferences_QueryStringDoesNotOverrideTheRoute()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.PatchAsJsonAsync(
            $"/v1/chat/channels/{chat.Peer}?PeerUserId={Guid.NewGuid()}", new { is_pinned = true });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MarkChannelRead_QueryStringDoesNotOverrideTheRoute()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.PostAsJsonAsync(
            $"/v1/chat/channels/{chat.Peer}/read?PeerUserId={Guid.NewGuid()}", new { message_id = chat.MessageId });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetMessages_QueryStringDoesNotOverrideTheRoute()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.GetAsync(
            $"/v1/chat/conversations/{chat.ConversationId}/messages?ConversationId={Ulid.NewUlid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetChannelByConversation_QueryStringDoesNotOverrideTheRoute()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.GetAsync(
            $"/v1/chat/conversations/{chat.ConversationId}?ConversationId={Ulid.NewUlid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetMessage_QueryStringDoesNotOverrideTheRoute()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.GetAsync($"/v1/chat/messages/{chat.MessageId}?MessageId={Ulid.NewUlid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("uppercase")]
    [InlineData("braces")]
    [InlineData("no hyphens")]
    public async Task SetChannelPreferences_WithANonCanonicalGuid_Returns400(string format)
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.PatchAsJsonAsync(
            $"/v1/chat/channels/{NonCanonical(chat.Peer, format)}", new { is_pinned = true });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task MarkChannelRead_WithAnUppercaseGuid_Returns400()
    {
        var chat = await ChatAsync();
        using var client = Client(chat.Caller);

        var response = await client.PostAsJsonAsync(
            $"/v1/chat/channels/{chat.Peer.ToUpperInvariant()}/read", new { message_id = chat.MessageId });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task StartConversation_WithAnUppercaseGuid_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();
        using var client = Client(caller);

        var response = await client.PostAsJsonAsync(
            "/v1/chat/conversations", new { recipient_id = recipient.ToUpperInvariant() });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static string NonCanonical(string id, string format) => format switch
    {
        "uppercase" => id.ToUpperInvariant(),
        "braces" => Guid.Parse(id).ToString("B"),
        _ => Guid.Parse(id).ToString("N")
    };

    private async Task<(string Caller, string Peer, string ConversationId, string MessageId)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        var messageId = await fixture.Seed.MessageAsync(conversationId, peer);
        return (caller, peer, conversationId, messageId);
    }

    private HttpClient Client(string userId) => fixture.CreateClient(TestTokens.Create(userId));
}
