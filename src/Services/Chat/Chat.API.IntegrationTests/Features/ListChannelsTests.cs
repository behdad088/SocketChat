using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Storage.Documents;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class ListChannelsTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/channels";

    [Fact]
    public async Task List_ReturnsChatsNewestFirst_PinnedOnTop()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var start = DateTimeOffset.UtcNow;
        var oldest = await ChatWithMessageAsync(caller, start);
        var middle = await ChatWithMessageAsync(caller, start.AddSeconds(1));
        var newest = await ChatWithMessageAsync(caller, start.AddSeconds(2));
        await fixture.Seed.SetPreferencesAsync(caller, oldest.Peer, null, true);

        using var body = await ListAsync(caller);

        ConversationIds(body).ShouldBe([oldest.ConversationId, newest.ConversationId, middle.ConversationId]);
    }

    [Fact]
    public async Task List_LeavesOutChatsWithoutMessages()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        await fixture.Seed.ConversationAsync(caller, peer);

        using var body = await ListAsync(caller);

        ConversationIds(body).ShouldBeEmpty();
    }

    [Fact]
    public async Task List_MapsTheChannelAndThePeer()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync("Test", "User");
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        var messageId = await fixture.Seed.MessageAsync(conversationId, peer, "test");

        using var body = await ListAsync(caller);

        var item = body.RootElement.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        item.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        var peerElement = item.GetProperty("peer");
        peerElement.GetProperty("user_id").GetString().ShouldBe(peer);
        peerElement.GetProperty("username").GetString().ShouldBe("test");
        peerElement.GetProperty("display_name").GetString().ShouldBe("Test User");
        peerElement.GetProperty("is_deleted").GetBoolean().ShouldBeFalse();
        item.GetProperty("state").GetString().ShouldBe("active");
        item.GetProperty("is_pinned").GetBoolean().ShouldBeFalse();
        item.GetProperty("last_message_id").GetString().ShouldBe(messageId);
        item.GetProperty("last_message_at").ValueKind.ShouldBe(JsonValueKind.String);
        item.GetProperty("latest_message_body").GetString().ShouldBe("test");
        item.GetProperty("unread_count").GetInt32().ShouldBe(1);
        item.GetProperty("last_read_message_id").ValueKind.ShouldBe(JsonValueKind.Null);
        body.RootElement.GetProperty("next_cursor").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task List_PeerWithoutNames_UsesTheUsername()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await ChatWithMessageAsync(caller, DateTimeOffset.UtcNow);

        using var body = await ListAsync(caller);

        Peer(body).GetProperty("display_name").GetString().ShouldBe("test");
    }

    [Fact]
    public async Task List_DeletedPeer_IsShownAsDeletedUser()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var chat = await ChatWithMessageAsync(caller, DateTimeOffset.UtcNow);
        await fixture.Seed.DeleteProfileAsync(chat.Peer);

        using var body = await ListAsync(caller);

        var peer = Peer(body);
        peer.GetProperty("user_id").GetString().ShouldBe(chat.Peer);
        peer.GetProperty("is_deleted").GetBoolean().ShouldBeTrue();
        peer.GetProperty("display_name").GetString().ShouldBe("Deleted user");
        peer.GetProperty("username").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task List_Archived_ReturnsOnlyArchivedChats_AndTheMainListKeepsMutedOnes()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var start = DateTimeOffset.UtcNow;
        var archived = await ChatWithMessageAsync(caller, start);
        var muted = await ChatWithMessageAsync(caller, start.AddSeconds(1));
        var active = await ChatWithMessageAsync(caller, start.AddSeconds(2));
        await fixture.Seed.SetPreferencesAsync(caller, archived.Peer, ChannelState.Archived, null);
        await fixture.Seed.SetPreferencesAsync(caller, muted.Peer, ChannelState.Muted, null);

        using var main = await ListAsync(caller);
        using var archive = await ListAsync(caller, "?archived=true");

        ConversationIds(main).ShouldBe([active.ConversationId, muted.ConversationId]);
        main.RootElement.GetProperty("items")[1].GetProperty("state").GetString().ShouldBe("muted");
        ConversationIds(archive).ShouldBe([archived.ConversationId]);
        archive.RootElement.GetProperty("items")[0].GetProperty("state").GetString().ShouldBe("archived");
    }

    [Fact]
    public async Task List_PagedOneAtATime_ReturnsEveryChatOnceInOrder()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var start = DateTimeOffset.UtcNow;
        var unpinnedOlder = await ChatWithMessageAsync(caller, start);
        var pinnedOlder = await ChatWithMessageAsync(caller, start.AddSeconds(1));
        var unpinnedNewest = await ChatWithMessageAsync(caller, start.AddSeconds(2));
        var pinnedNewest = await ChatWithMessageAsync(caller, start.AddSeconds(3));
        await fixture.Seed.SetPreferencesAsync(caller, pinnedOlder.Peer, null, true);
        await fixture.Seed.SetPreferencesAsync(caller, pinnedNewest.Peer, null, true);

        var pages = new List<string[]>();
        string? cursor = null;
        do
        {
            using var body = await ListAsync(caller, cursor is null ? "?limit=1" : $"?limit=1&cursor={cursor}");
            pages.Add(ConversationIds(body));
            cursor = body.RootElement.GetProperty("next_cursor").GetString();
        } while (cursor is not null && pages.Count < 10);

        pages.SelectMany(page => page).ShouldBe([
            pinnedNewest.ConversationId, pinnedOlder.ConversationId,
            unpinnedNewest.ConversationId, unpinnedOlder.ConversationId]);
        pages.ShouldAllBe(page => page.Length == 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task List_WithLimitOutOfRange_Returns400(int limit)
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await GetAsync(caller, $"?limit={limit}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("not-a-cursor")]
    [InlineData("1.lowercase")]
    [InlineData("2.uppercase")]
    public async Task List_WithAnInvalidCursor_Returns400(string cursor)
    {
        var caller = await fixture.Seed.ProfileAsync();
        var ulid = Ulid.NewUlid().ToString();
        var encoded = cursor switch
        {
            "1.lowercase" => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"1.{ulid.ToLowerInvariant()}")),
            "2.uppercase" => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"2.{ulid}")),
            _ => cursor
        };

        (await GetAsync(caller, $"?cursor={encoded}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_ShowsWhetherEachPeerIsOnline()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var start = DateTimeOffset.UtcNow;
        var online = await ChatWithMessageAsync(caller, start);
        var offline = await ChatWithMessageAsync(caller, start.AddSeconds(1));
        var lastOnline = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        await fixture.Seed.SetLastOnlineAsync(offline.Peer, lastOnline);
        await using var onlineConnection = await fixture.ConnectUserAsync(online.Peer);

        using var body = await ListAsync(caller);

        var peers = body.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("peer"))
            .ToDictionary(peer => peer.GetProperty("user_id").GetString()!);
        peers[online.Peer].GetProperty("is_online").GetBoolean().ShouldBeTrue();
        peers[offline.Peer].GetProperty("is_online").GetBoolean().ShouldBeFalse();
        peers[offline.Peer].GetProperty("last_online").GetDateTimeOffset().ShouldBe(lastOnline);
    }

    [Fact]
    public async Task List_WhenPresenceFails_Returns503()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var chat = await ChatWithMessageAsync(caller, DateTimeOffset.UtcNow);
        fixture.Faults.FailPresence(chat.Peer);

        (await GetAsync(caller, string.Empty)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task List_WithoutTheReadPermission_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await GetAsync(caller, string.Empty, [ChatPermissions.Write])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task List_ShowsTheLatestCall()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        await fixture.Seed.CallEntryAsync(conversationId, peer, "missed");

        using var body = await ListAsync(caller);

        var item = body.RootElement.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("latest_message_body").GetString().ShouldBe("");
        var latestCall = item.GetProperty("latest_call");
        latestCall.GetProperty("caller_id").GetString().ShouldBe(peer);
        latestCall.GetProperty("outcome").GetString().ShouldBe("missed");
        latestCall.GetProperty("duration_seconds").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task List_WithATextLast_HasNoLatestCall()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await ChatWithMessageAsync(caller, DateTimeOffset.UtcNow);

        using var body = await ListAsync(caller);

        body.RootElement.GetProperty("items")[0].GetProperty("latest_call").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    private async Task<(string Peer, string ConversationId)> ChatWithMessageAsync(string caller, DateTimeOffset at)
    {
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        await fixture.Seed.MessageAsync(conversationId, peer, "test", at);
        return (peer, conversationId);
    }

    private async Task<HttpResponseMessage> GetAsync(string caller, string query, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.GetAsync($"{Path}{query}");
    }

    private async Task<JsonDocument> ListAsync(string caller, string query = "")
    {
        var response = await GetAsync(caller, query);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static string[] ConversationIds(JsonDocument body) =>
        body.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("conversation_id").GetString()!)
            .ToArray();

    private static JsonElement Peer(JsonDocument body) =>
        body.RootElement.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("peer");
}
