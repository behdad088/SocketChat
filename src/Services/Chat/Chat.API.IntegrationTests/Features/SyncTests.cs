using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Commands;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class SyncTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/sync";

    // A valid ULID whose timestamp is past year 9999, where Ulid.Time throws.
    private const string MaxUlid = "7ZZZZZZZZZZZZZZZZZZZZZZZZZ";

    private IPendingMessageCache Cache => fixture.Factory.Services.GetRequiredService<IPendingMessageCache>();

    [Fact]
    public async Task Sync_ReturnsNewAndChangedMessages()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var first = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-10));
        var second = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-8));
        var third = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-6));
        await fixture.Seed.EditMessageAsync(first, peer, "test edited");

        using var body = await SyncOkAsync(caller, Checkpoint(conversationId, second));

        var entry = Single(body);
        entry.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        entry.GetProperty("status").GetString().ShouldBe("ok");
        Ids(entry, "new_messages").ShouldBe([second, third]);
        Ids(entry, "changed_messages").ShouldBe([first]);
        entry.GetProperty("changed_messages")[0].GetProperty("content").GetString().ShouldBe("test edited");
        entry.GetProperty("pending_messages").GetArrayLength().ShouldBe(0);
        entry.GetProperty("is_complete").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Sync_ReturnsPendingMessages()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var createdAt = new DateTimeOffset(2026, 12, 28, 10, 0, 0, 123, TimeSpan.Zero);
        var pending = new MessageCreatedEvent(
            Ulid.NewUlid(DateTimeOffset.UtcNow).ToString(), conversationId, peer, caller, "test", null, createdAt);
        await Cache.AddAsync(pending);

        using var body = await SyncOkAsync(caller, Checkpoint(conversationId, Ulid.NewUlid().ToString()));

        var item = Single(body).GetProperty("pending_messages").EnumerateArray().Single();
        item.GetProperty("id").GetString().ShouldBe(pending.MessageId);
        item.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        item.GetProperty("sender_id").GetString().ShouldBe(peer);
        item.GetProperty("content").GetString().ShouldBe("test");
        item.GetProperty("replied_to").ValueKind.ShouldBe(JsonValueKind.Null);
        item.GetProperty("created_at").GetDateTimeOffset().ShouldBe(createdAt);
    }

    [Fact]
    public async Task Sync_ReturnsNewCallEntriesWithTheirCall()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var first = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-10));
        var entry = await fixture.Seed.CallEntryAsync(conversationId, peer, "declined", createdAt: now.AddMinutes(-8));

        using var body = await SyncOkAsync(caller, Checkpoint(conversationId, first));

        var message = Single(body).GetProperty("new_messages").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == entry);
        message.GetProperty("kind").GetString().ShouldBe("call");
        message.GetProperty("call").GetProperty("outcome").GetString().ShouldBe("declined");
    }

    [Fact]
    public async Task Sync_ReturnsPendingCallEntriesWithTheirCall()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var pending = new MessageCreatedEvent(
            Ulid.NewUlid(DateTimeOffset.UtcNow).ToString(), conversationId, peer, caller, "", null,
            DateTimeOffset.UtcNow, "call", new CallDetails("call-test", "completed", 61));
        await Cache.AddAsync(pending);

        using var body = await SyncOkAsync(caller, Checkpoint(conversationId, Ulid.NewUlid().ToString()));

        var item = Single(body).GetProperty("pending_messages").EnumerateArray().Single();
        item.GetProperty("kind").GetString().ShouldBe("call");
        item.GetProperty("call").GetProperty("call_id").GetString().ShouldBe("call-test");
        item.GetProperty("call").GetProperty("duration_seconds").GetInt32().ShouldBe(61);
    }

    [Fact]
    public async Task Sync_LeavesOutPendingEntriesThatAreAlreadySaved()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var messageId = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-10));
        await fixture.Seed.EditMessageAsync(messageId, peer, "test edited");
        await Cache.AddAsync(new MessageCreatedEvent(
            messageId, conversationId, peer, caller, "test", null, now.AddMinutes(-10)));

        using var body = await SyncOkAsync(
            caller, Checkpoint(conversationId, Ulid.NewUlid(now.AddMinutes(-5)).ToString()));

        var entry = Single(body);
        entry.GetProperty("pending_messages").GetArrayLength().ShouldBe(0);
        Ids(entry, "changed_messages").ShouldBe([messageId]);
        entry.GetProperty("changed_messages")[0].GetProperty("content").GetString().ShouldBe("test edited");
    }

    [Fact]
    public async Task Sync_ReturnsAPendingMessageSavedBehindTheCheckpointAsNew()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var lateId = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-10));
        await Cache.AddAsync(new MessageCreatedEvent(
            lateId, conversationId, peer, caller, "test", null, now.AddMinutes(-10)));
        var laterId = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: now.AddMinutes(-2));

        using var body = await SyncOkAsync(caller, Checkpoint(conversationId, laterId));

        var entry = Single(body);
        entry.GetProperty("pending_messages").GetArrayLength().ShouldBe(0);
        Ids(entry, "new_messages").ShouldBe([lateId, laterId]);
    }

    [Fact]
    public async Task Sync_WhenAPendingMessageIsSavedDuringTheRequest_ReturnsIt()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        var message = new MessageCreatedEvent(
            Ulid.NewUlid(createdAt).ToString(), conversationId, peer, caller, "test", null, createdAt);
        await Cache.AddAsync(message);
        fixture.Faults.AfterPendingList(conversationId, async () =>
        {
            await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
            await fixture.Factory.Services.GetRequiredService<PersistMessage>()(session,
                new PersistMessageParameters(message.MessageId, conversationId, peer, "test", null, createdAt),
                CancellationToken.None);
            await session.SaveChangesAsync();
        });

        using var body = await SyncOkAsync(
            caller, Checkpoint(conversationId, Ulid.NewUlid(now.AddMinutes(-10)).ToString()));

        var entry = Single(body);
        Ids(entry, "new_messages")
            .Concat(entry.GetProperty("pending_messages").EnumerateArray().Select(p => p.GetProperty("id").GetString()!))
            .ShouldContain(message.MessageId);
    }

    [Fact]
    public async Task Sync_WhenAPendingMessageIsSavedAfterTheSavedCheck_ReturnsItOnlyAsNew()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        var message = new MessageCreatedEvent(
            Ulid.NewUlid(createdAt).ToString(), conversationId, peer, caller, "test", null, createdAt);
        await Cache.AddAsync(message);
        fixture.Faults.BeforeMessageChanges(conversationId, async () =>
        {
            await using var session =
                fixture.Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
            await fixture.Factory.Services.GetRequiredService<PersistMessage>()(session,
                new PersistMessageParameters(message.MessageId, conversationId, peer, "test", null, createdAt),
                CancellationToken.None);
            await session.SaveChangesAsync();
            await Cache.RemoveAsync(conversationId, message.MessageId);
        });

        using var body = await SyncOkAsync(
            caller, Checkpoint(conversationId, Ulid.NewUlid(now.AddMinutes(-10)).ToString()));

        var entry = Single(body);
        Ids(entry, "new_messages").ShouldBe([message.MessageId]);
        entry.GetProperty("pending_messages").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Sync_ReadsThePendingCacheForEveryConversationConcurrently()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var first = await fixture.Seed.ConversationAsync(caller, await fixture.Seed.ProfileAsync());
        var second = await fixture.Seed.ConversationAsync(caller, await fixture.Seed.ProfileAsync());
        var firstListed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondListed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Each read waits for the other to have happened: read one after the other, the first times out.
        fixture.Faults.AfterPendingList(first, async () =>
        {
            firstListed.SetResult();
            await secondListed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        });
        fixture.Faults.AfterPendingList(second, async () =>
        {
            secondListed.SetResult();
            await firstListed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        });
        var lastSeenId = Ulid.NewUlid().ToString();

        using var body = await SyncOkAsync(caller, Checkpoint(first, lastSeenId), Checkpoint(second, lastSeenId));

        body.RootElement.GetProperty("conversations").GetArrayLength().ShouldBe(2);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"conversations\":null}")]
    public async Task Sync_WithoutConversations_Returns400(string body)
    {
        var caller = await fixture.Seed.ProfileAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller));

        using var response = await client.PostAsync(
            Path, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sync_ForAConversationYouAreNotIn_ReturnsNotFound()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var (_, _, otherConversation) = await ChatAsync();
        var unknown = Ulid.NewUlid().ToString();

        using var body = await SyncOkAsync(
            caller, Checkpoint(otherConversation, Ulid.NewUlid().ToString()), Checkpoint(unknown, Ulid.NewUlid().ToString()));

        var entries = body.RootElement.GetProperty("conversations").EnumerateArray().ToList();
        entries.Count.ShouldBe(2);
        foreach (var (entry, conversationId) in entries.Zip([otherConversation, unknown]))
        {
            entry.EnumerateObject().Select(property => property.Name).ShouldBe(["conversation_id", "status"]);
            entry.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
            entry.GetProperty("status").GetString().ShouldBe("not_found");
        }
    }

    [Fact]
    public async Task Sync_KeepsTheRequestOrder()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var conversations = new List<string>();
        for (var i = 0; i < 3; i++)
            conversations.Add(await fixture.Seed.ConversationAsync(caller, await fixture.Seed.ProfileAsync()));
        conversations.Reverse();

        using var body = await SyncOkAsync(
            caller, conversations.Select(id => Checkpoint(id, Ulid.NewUlid().ToString())).ToArray());

        body.RootElement.GetProperty("conversations").EnumerateArray()
            .Select(entry => entry.GetProperty("conversation_id").GetString())
            .ShouldBe(conversations);
    }

    [Fact]
    public async Task Sync_WithMoreThanAHundredChanges_IsIncomplete()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var start = DateTimeOffset.UtcNow;
        for (var i = 0; i < 101; i++)
            await fixture.Seed.MessageAsync(conversationId, peer, createdAt: start.AddMilliseconds(i));

        using var body = await SyncOkAsync(
            caller, Checkpoint(conversationId, Ulid.NewUlid(start.AddMinutes(-10)).ToString()));

        var entry = Single(body);
        entry.GetProperty("new_messages").GetArrayLength().ShouldBe(100);
        entry.GetProperty("is_complete").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Sync_WhenTheCacheFails_Returns503()
    {
        var (caller, _, conversationId) = await ChatAsync();
        fixture.Faults.FailPendingCache(conversationId);

        using var response = await SyncAsync(caller, Checkpoint(conversationId, Ulid.NewUlid().ToString()));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("no conversations")]
    [InlineData("101 conversations")]
    [InlineData("lowercase last_seen_id")]
    [InlineData("lowercase last_seen_revision_id")]
    [InlineData("duplicate conversation_id")]
    [InlineData("last_seen_id past year 9999")]
    [InlineData("last_seen_revision_id past year 9999")]
    public async Task Sync_WithAnInvalidBody_Returns400(string invalid)
    {
        var (caller, _, conversationId) = await ChatAsync();
        var lastSeen = Ulid.NewUlid().ToString();
        object[] checkpoints = invalid switch
        {
            "no conversations" => [],
            "101 conversations" => Enumerable.Range(0, 101)
                .Select(_ => Checkpoint(Ulid.NewUlid().ToString(), lastSeen)).ToArray(),
            "lowercase last_seen_id" => [Checkpoint(conversationId, lastSeen.ToLowerInvariant())],
            "lowercase last_seen_revision_id" => [Checkpoint(conversationId, lastSeen, lastSeen.ToLowerInvariant())],
            "last_seen_id past year 9999" => [Checkpoint(conversationId, MaxUlid)],
            "last_seen_revision_id past year 9999" => [Checkpoint(conversationId, lastSeen, MaxUlid)],
            _ => [Checkpoint(conversationId, lastSeen), Checkpoint(conversationId, lastSeen)]
        };

        using var response = await SyncAsync(caller, checkpoints);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sync_WithoutTheReadPermission_Returns403()
    {
        var (caller, _, conversationId) = await ChatAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: [ChatPermissions.Write]));

        using var response = await client.PostAsJsonAsync(
            Path, new { conversations = new[] { Checkpoint(conversationId, Ulid.NewUlid().ToString()) } });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<(string Caller, string Peer, string ConversationId)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        return (caller, peer, await fixture.Seed.ConversationAsync(caller, peer));
    }

    private static object Checkpoint(string conversationId, string lastSeenId, string? lastSeenRevisionId = null) => new
    {
        conversation_id = conversationId,
        last_seen_id = lastSeenId,
        last_seen_revision_id = lastSeenRevisionId
    };

    private async Task<HttpResponseMessage> SyncAsync(string caller, params object[] checkpoints)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        return await client.PostAsJsonAsync(Path, new { conversations = checkpoints });
    }

    private async Task<JsonDocument> SyncOkAsync(string caller, params object[] checkpoints)
    {
        using var response = await SyncAsync(caller, checkpoints);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Single(JsonDocument body) =>
        body.RootElement.GetProperty("conversations").EnumerateArray().Single();

    private static string[] Ids(JsonElement entry, string property) =>
        entry.GetProperty(property).EnumerateArray().Select(message => message.GetProperty("id").GetString()!).ToArray();
}
