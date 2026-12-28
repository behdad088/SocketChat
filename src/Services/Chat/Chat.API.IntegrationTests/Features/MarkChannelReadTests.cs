using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class MarkChannelReadTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Read_UpToTheLatest_Returns200WithZeroUnread()
    {
        var chat = await ChatAsync();

        using var body = await ReadOkAsync(chat.Caller, chat.Peer, chat.Second);

        body.RootElement.GetProperty("unread_count").GetInt32().ShouldBe(0);
        body.RootElement.GetProperty("last_read_message_id").GetString().ShouldBe(chat.Second);
        body.RootElement.GetProperty("conversation_id").GetString().ShouldBe(chat.ConversationId);
    }

    [Fact]
    public async Task Read_UpToTheFirst_LeavesOneUnread()
    {
        var chat = await ChatAsync();

        using var body = await ReadOkAsync(chat.Caller, chat.Peer, chat.First);

        body.RootElement.GetProperty("unread_count").GetInt32().ShouldBe(1);
        body.RootElement.GetProperty("last_read_message_id").GetString().ShouldBe(chat.First);
    }

    [Fact]
    public async Task Read_WithAnOlderMessageId_ChangesNothingAndPushesNothing()
    {
        var chat = await ChatAsync();
        (await ReadOkAsync(chat.Caller, chat.Peer, chat.Second)).Dispose();
        await using var connection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(chat.Caller));
        var received = Receive(connection);
        await fixture.WaitForUserSubscribersAsync(chat.Caller, hosts: 1);

        using var body = await ReadOkAsync(chat.Caller, chat.Peer, chat.First);

        body.RootElement.GetProperty("last_read_message_id").GetString().ShouldBe(chat.Second);
        body.RootElement.GetProperty("unread_count").GetInt32().ShouldBe(0);
        await Task.Delay(SilenceWindow);
        received.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_WithAPendingMessageId_IsAccepted()
    {
        var chat = await ChatAsync();
        var pending = Ulid.NewUlid().ToString();

        using var body = await ReadOkAsync(chat.Caller, chat.Peer, pending);

        body.RootElement.GetProperty("last_read_message_id").GetString().ShouldBe(pending);
    }

    [Fact]
    public async Task Read_WithAMessageIdThirtySecondsAhead_IsAccepted()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, Ulid.NewUlid(DateTimeOffset.UtcNow.AddSeconds(30)).ToString()))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Read_WithAMessageIdFiveMinutesAhead_Returns400()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, Ulid.NewUlid(DateTimeOffset.UtcNow.AddMinutes(5)).ToString()))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Read_WithTheLargestUlid_Returns400()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, "7ZZZZZZZZZZZZZZZZZZZZZZZZZ"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Read_WithAWronglyTypedMessageId_Returns400()
    {
        var chat = await ChatAsync();
        using var client = fixture.CreateClient(TestTokens.Create(chat.Caller));

        (await client.PostAsJsonAsync($"/v1/chat/channels/{chat.Peer}/read", new { message_id = 42 }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Read_WithALowercaseUlid_Returns400()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, chat.Second.ToLowerInvariant()))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Read_WithAPeerThatIsNotAGuid_Returns400()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, "test", chat.Second)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Read_ForAChatYouAreNotIn_Returns404()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, Guid.NewGuid().ToString(), chat.Second))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Read_PushesChannelUpdatedToTheCaller_AndNothingToThePeer()
    {
        var chat = await ChatAsync();
        await using var callerConnection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(chat.Caller));
        await using var peerConnection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(chat.Peer));
        var callerReceived = Receive(callerConnection);
        var peerReceived = Receive(peerConnection);
        await fixture.WaitForUserSubscribersAsync(chat.Caller, hosts: 1);
        await fixture.WaitForUserSubscribersAsync(chat.Peer, hosts: 1);

        (await ReadOkAsync(chat.Caller, chat.Peer, chat.Second)).Dispose();

        (await callerReceived.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ChannelUpdatedNotification(chat.ConversationId, chat.Peer, "active", false, chat.Second, 0));
        await Task.Delay(SilenceWindow);
        peerReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_WithoutTheWritePermission_Returns403()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, chat.Second, [ChatPermissions.Read]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Read_WithoutTheReadPermission_Returns403()
    {
        var chat = await ChatAsync();

        (await ReadAsync(chat.Caller, chat.Peer, chat.Second, [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<(string Caller, string Peer, string ConversationId, string First, string Second)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        var start = DateTimeOffset.UtcNow.AddSeconds(-10);
        var first = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: start);
        var second = await fixture.Seed.MessageAsync(conversationId, peer, createdAt: start.AddSeconds(1));
        return (caller, peer, conversationId, first, second);
    }

    private async Task<HttpResponseMessage> ReadAsync(
        string caller, string peer, string messageId, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.PostAsJsonAsync($"/v1/chat/channels/{peer}/read", new { message_id = messageId });
    }

    private async Task<JsonDocument> ReadOkAsync(string caller, string peer, string messageId)
    {
        var response = await ReadAsync(caller, peer, messageId);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static Task<ChannelUpdatedNotification> Receive(HubConnection connection)
    {
        var received = new TaskCompletionSource<ChannelUpdatedNotification>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<ChannelUpdatedNotification>(
            nameof(IChatClient.ChannelUpdated), notification => received.TrySetResult(notification));
        return received.Task;
    }
}
