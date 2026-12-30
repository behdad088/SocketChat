using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class ReadReceiptTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ReadPosition_InTheList_FollowsBothSettings(bool callerOn, bool peerOn)
    {
        var chat = await ReadChatAsync(callerOn, peerOn);

        using var body = await GetJsonAsync(chat.Caller, "/v1/chat/channels");

        var item = body.RootElement.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        PositionOf(item).ShouldBe(callerOn && peerOn ? chat.ReadByPeer : null);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ReadPosition_InSync_FollowsBothSettings(bool callerOn, bool peerOn)
    {
        var chat = await ReadChatAsync(callerOn, peerOn);
        using var client = fixture.CreateClient(TestTokens.Create(chat.Caller));

        using var response = await client.PostAsJsonAsync("/v1/chat/sync", new
        {
            conversations = new[] { new { conversation_id = chat.ConversationId, last_seen_id = chat.ReadByPeer } }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var conversation = body.RootElement.GetProperty("conversations").EnumerateArray().ShouldHaveSingleItem();
        PositionOf(conversation).ShouldBe(callerOn && peerOn ? chat.ReadByPeer : null);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ReadPosition_InTheMarkReadResponse_FollowsBothSettings(bool callerOn, bool peerOn)
    {
        var chat = await ReadChatAsync(callerOn, peerOn);
        var fromPeer = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Peer);

        var response = await ReadAsync(chat.Caller, chat.Peer, fromPeer);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        PositionOf(body.RootElement).ShouldBe(callerOn && peerOn ? chat.ReadByPeer : null);
    }

    [Fact]
    public async Task ReadPosition_WhenThePeerHasNoSettings_IsVisible()
    {
        var chat = await ReadChatAsync(callerOn: true, peerOn: null);

        using var body = await GetJsonAsync(chat.Caller, "/v1/chat/channels");

        PositionOf(body.RootElement.GetProperty("items").EnumerateArray().ShouldHaveSingleItem())
            .ShouldBe(chat.ReadByPeer);
    }

    [Fact]
    public async Task MarkRead_WithBothOn_PushesReadReceiptToThePeer()
    {
        var chat = await ChatAsync();
        var fromCaller = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Caller);
        await using var callerConnection = await fixture.ConnectUserAsync(chat.Caller);
        var received = ReceiveReadReceipt(callerConnection, chat.Peer);

        (await ReadAsync(chat.Peer, chat.Caller, fromCaller)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await received.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ReadReceiptNotification(chat.ConversationId, chat.Peer, fromCaller));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MarkRead_WithEitherOff_PushesNoReadReceipt(bool callerOn, bool peerOn)
    {
        var chat = await ChatAsync();
        await fixture.Seed.SetReadReceiptsAsync(chat.Caller, callerOn);
        await fixture.Seed.SetReadReceiptsAsync(chat.Peer, peerOn);
        var fromCaller = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Caller);
        await using var callerConnection = await fixture.ConnectUserAsync(chat.Caller);
        var received = ReceiveReadReceipt(callerConnection, chat.Peer);

        (await ReadAsync(chat.Peer, chat.Caller, fromCaller)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await Task.Delay(SilenceWindow);
        received.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task MarkRead_ThatDoesNotMove_PushesNothing()
    {
        var chat = await ChatAsync();
        var fromCaller = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Caller);
        await fixture.Seed.MarkReadAsync(chat.Peer, chat.Caller, fromCaller);
        await using var callerConnection = await fixture.ConnectUserAsync(chat.Caller);
        var received = ReceiveReadReceipt(callerConnection, chat.Peer);

        (await ReadAsync(chat.Peer, chat.Caller, fromCaller)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await Task.Delay(SilenceWindow);
        received.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task TurningReceiptsOff_HidesThePositionOnBothSides()
    {
        var chat = await BothReadChatAsync();
        var emptyPeer = await fixture.Seed.ProfileAsync();
        await fixture.Seed.ConversationAsync(chat.Caller, emptyPeer);
        await using var callerConnection = await fixture.ConnectUserAsync(chat.Caller);
        await using var peerConnection = await fixture.ConnectUserAsync(chat.Peer);
        await using var emptyPeerConnection = await fixture.ConnectUserAsync(emptyPeer);
        var toCaller = ReceiveReadReceipt(callerConnection, chat.Peer);
        var toPeer = ReceiveReadReceipt(peerConnection, chat.Caller);
        var toEmptyPeer = ReceiveReadReceipt(emptyPeerConnection, chat.Caller);

        (await PutSettingsAsync(chat.Caller, readReceipts: false)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await toCaller.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ReadReceiptNotification(chat.ConversationId, chat.Peer, null));
        (await toPeer.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ReadReceiptNotification(chat.ConversationId, chat.Caller, null));
        await Task.Delay(SilenceWindow);
        toEmptyPeer.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task TurningReceiptsOn_RevealsIt()
    {
        var chat = await BothReadChatAsync();
        await fixture.Seed.SetReadReceiptsAsync(chat.Caller, false);
        await using var callerConnection = await fixture.ConnectUserAsync(chat.Caller);
        await using var peerConnection = await fixture.ConnectUserAsync(chat.Peer);
        var toCaller = ReceiveReadReceipt(callerConnection, chat.Peer);
        var toPeer = ReceiveReadReceipt(peerConnection, chat.Caller);

        (await PutSettingsAsync(chat.Caller, readReceipts: true)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await toCaller.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ReadReceiptNotification(chat.ConversationId, chat.Peer, chat.ReadByPeer));
        (await toPeer.WaitAsync(ReceiveTimeout))
            .ShouldBe(new ReadReceiptNotification(chat.ConversationId, chat.Caller, chat.ReadByCaller));
    }

    private async Task<(string Caller, string Peer, string ConversationId)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        return (caller, peer, await fixture.Seed.ConversationAsync(caller, peer));
    }

    // The caller sent a message and the peer read it. A null setting leaves the user without a settings document.
    private async Task<(string Caller, string Peer, string ConversationId, string ReadByPeer)> ReadChatAsync(
        bool? callerOn, bool? peerOn)
    {
        var (caller, peer, conversationId) = await ChatAsync();
        if (callerOn is { } callerSetting)
        {
            await fixture.Seed.SetReadReceiptsAsync(caller, !callerSetting);
            await fixture.Seed.SetReadReceiptsAsync(caller, callerSetting);
        }

        if (peerOn is { } peerSetting)
        {
            await fixture.Seed.SetReadReceiptsAsync(peer, !peerSetting);
            await fixture.Seed.SetReadReceiptsAsync(peer, peerSetting);
        }

        var fromCaller = await fixture.Seed.MessageAsync(conversationId, caller);
        await fixture.Seed.MarkReadAsync(peer, caller, fromCaller);
        return (caller, peer, conversationId, fromCaller);
    }

    private async Task<(string Caller, string Peer, string ConversationId, string ReadByPeer, string ReadByCaller)>
        BothReadChatAsync()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        var fromCaller = await fixture.Seed.MessageAsync(conversationId, caller);
        await fixture.Seed.MarkReadAsync(peer, caller, fromCaller);
        var fromPeer = await fixture.Seed.MessageAsync(conversationId, peer);
        await fixture.Seed.MarkReadAsync(caller, peer, fromPeer);
        return (caller, peer, conversationId, fromCaller, fromPeer);
    }

    private async Task<HttpResponseMessage> ReadAsync(string reader, string peer, string messageId)
    {
        using var client = fixture.CreateClient(TestTokens.Create(reader));
        return await client.PostAsJsonAsync($"/v1/chat/channels/{peer}/read", new { message_id = messageId });
    }

    private async Task<HttpResponseMessage> PutSettingsAsync(string caller, bool readReceipts)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        return await client.PutAsJsonAsync("/v1/chat/settings", new { read_receipts = readReceipts });
    }

    private async Task<JsonDocument> GetJsonAsync(string caller, string path)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        using var response = await client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    // Sync leaves out the fields of a conversation that are null.
    private static string? PositionOf(JsonElement element) =>
        element.TryGetProperty("peer_last_read_message_id", out var position) ? position.GetString() : null;

    private static Task<ReadReceiptNotification> ReceiveReadReceipt(HubConnection connection, string readerId)
    {
        var received = new TaskCompletionSource<ReadReceiptNotification>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<ReadReceiptNotification>(nameof(IChatClient.ReadReceipt), notification =>
        {
            if (notification.ReaderId == readerId)
                received.TrySetResult(notification);
        });
        return received.Task;
    }
}
