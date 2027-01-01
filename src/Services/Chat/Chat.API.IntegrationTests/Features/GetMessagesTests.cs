using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class GetMessagesTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Messages_ReturnsNewestFirst_WithTheMessageFields()
    {
        var chat = await ChatAsync();
        var ids = await MessagesAsync(chat, 3);

        using var body = await PageOkAsync(chat.Caller, chat.ConversationId);

        MessageIds(body).ShouldBe(ids.AsEnumerable().Reverse().ToArray());
        var newest = body.RootElement.GetProperty("messages")[0];
        newest.GetProperty("conversation_id").GetString().ShouldBe(chat.ConversationId);
        newest.GetProperty("sender_id").GetString().ShouldBe(chat.Peer);
        newest.GetProperty("content").GetString().ShouldBe("test");
        newest.GetProperty("is_deleted").GetBoolean().ShouldBeFalse();
        newest.GetProperty("is_edited").GetBoolean().ShouldBeFalse();
        newest.GetProperty("revision_id").ValueKind.ShouldBe(JsonValueKind.Null);
        newest.GetProperty("created_at").ValueKind.ShouldBe(JsonValueKind.String);
        newest.GetProperty("reactions").GetArrayLength().ShouldBe(0);
        body.RootElement.GetProperty("next_before").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Messages_PagedWithBefore_ReturnsEveryMessageOnce()
    {
        var chat = await ChatAsync();
        var ids = await MessagesAsync(chat, 5);

        var pages = new List<string[]>();
        string? before = null;
        do
        {
            using var body = await PageOkAsync(
                chat.Caller, chat.ConversationId, before is null ? "?limit=2" : $"?limit=2&before={before}");
            pages.Add(MessageIds(body));
            before = body.RootElement.GetProperty("next_before").GetString();
        } while (before is not null && pages.Count < 10);

        pages.Select(page => page.Length).ShouldBe([2, 2, 1]);
        pages.SelectMany(page => page).ShouldBe(ids.AsEnumerable().Reverse().ToArray());
    }

    [Fact]
    public async Task Messages_DefaultLimitIs50()
    {
        var chat = await ChatAsync();
        await MessagesAsync(chat, 51);

        using var body = await PageOkAsync(chat.Caller, chat.ConversationId);

        MessageIds(body).Length.ShouldBe(50);
        body.RootElement.GetProperty("next_before").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task Messages_IncludesDeletedMessagesWithEmptyContent()
    {
        var chat = await ChatAsync();
        var messageId = (await MessagesAsync(chat, 1))[0];
        await fixture.Seed.DeleteMessageAsync(messageId, chat.Peer);

        using var body = await PageOkAsync(chat.Caller, chat.ConversationId);

        var message = body.RootElement.GetProperty("messages").EnumerateArray().ShouldHaveSingleItem();
        message.GetProperty("id").GetString().ShouldBe(messageId);
        message.GetProperty("is_deleted").GetBoolean().ShouldBeTrue();
        message.GetProperty("content").GetString().ShouldBe(string.Empty);
        message.GetProperty("deleted_at").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task Messages_ForAConversationYouAreNotIn_Returns404()
    {
        var chat = await ChatAsync();
        var outsider = await fixture.Seed.ProfileAsync();

        (await GetAsync(outsider, chat.ConversationId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Messages_ForAnUnknownConversation_Returns404()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await GetAsync(caller, Ulid.NewUlid().ToString())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("conversation")]
    [InlineData("before")]
    public async Task Messages_WithALowercaseUlid_Returns400(string where)
    {
        var chat = await ChatAsync();
        var lowercase = Ulid.NewUlid().ToString().ToLowerInvariant();

        var response = where == "conversation"
            ? await GetAsync(chat.Caller, chat.ConversationId.ToLowerInvariant())
            : await GetAsync(chat.Caller, chat.ConversationId, $"?before={lowercase}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Messages_WithLimitOutOfRange_Returns400(int limit)
    {
        var chat = await ChatAsync();

        (await GetAsync(chat.Caller, chat.ConversationId, $"?limit={limit}"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Messages_WithoutTheReadPermission_Returns403()
    {
        var chat = await ChatAsync();

        (await GetAsync(chat.Caller, chat.ConversationId, permissions: [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Messages_ReturnsCallEntriesWithTheirCall()
    {
        var chat = await ChatAsync();
        var entry = await fixture.Seed.CallEntryAsync(chat.ConversationId, chat.Peer, "completed", 252);

        using var body = await PageOkAsync(chat.Caller, chat.ConversationId);

        var message = body.RootElement.GetProperty("messages")[0];
        message.GetProperty("id").GetString().ShouldBe(entry);
        message.GetProperty("kind").GetString().ShouldBe("call");
        message.GetProperty("content").GetString().ShouldBe("");
        var call = message.GetProperty("call");
        call.GetProperty("call_id").GetString().ShouldBe("call-" + entry);
        call.GetProperty("outcome").GetString().ShouldBe("completed");
        call.GetProperty("duration_seconds").GetInt32().ShouldBe(252);
    }

    [Fact]
    public async Task Messages_TextMessage_HasKindTextAndNoCall()
    {
        var chat = await ChatAsync();
        await MessagesAsync(chat, 1);

        using var body = await PageOkAsync(chat.Caller, chat.ConversationId);

        var message = body.RootElement.GetProperty("messages")[0];
        message.GetProperty("kind").GetString().ShouldBe("text");
        message.TryGetProperty("call", out _).ShouldBeFalse();
        message.EnumerateObject().Select(property => property.Name).ShouldBe(
        [
            "id", "revision_id", "conversation_id", "sender_id", "content", "replied_to", "reactions", "created_at",
            "updated_at", "is_edited", "is_deleted", "deleted_at", "kind"
        ], ignoreOrder: true);
    }

    private async Task<(string Caller, string Peer, string ConversationId)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        return (caller, peer, await fixture.Seed.ConversationAsync(caller, peer));
    }

    private async Task<string[]> MessagesAsync((string Caller, string Peer, string ConversationId) chat, int count)
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        var ids = new string[count];
        for (var i = 0; i < count; i++)
            ids[i] = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Peer, createdAt: start.AddSeconds(i));
        return ids;
    }

    private async Task<HttpResponseMessage> GetAsync(
        string caller, string conversationId, string query = "", string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.GetAsync($"/v1/chat/conversations/{conversationId}/messages{query}");
    }

    private async Task<JsonDocument> PageOkAsync(string caller, string conversationId, string query = "")
    {
        var response = await GetAsync(caller, conversationId, query);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static string[] MessageIds(JsonDocument body) =>
        body.RootElement.GetProperty("messages").EnumerateArray()
            .Select(message => message.GetProperty("id").GetString()!)
            .ToArray();
}
