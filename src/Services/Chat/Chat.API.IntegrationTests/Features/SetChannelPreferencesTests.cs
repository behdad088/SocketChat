using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class SetChannelPreferencesTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Patch_Pin_Returns200WithTheNewStateAndSavesIt()
    {
        var (caller, peer, conversationId) = await ChatAsync();

        var response = await PatchAsync(caller, peer, new { is_pinned = true });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        body.RootElement.GetProperty("peer_user_id").GetString().ShouldBe(peer);
        body.RootElement.GetProperty("is_pinned").GetBoolean().ShouldBeTrue();
        body.RootElement.GetProperty("state").GetString().ShouldBe("active");
        body.RootElement.GetProperty("unread_count").GetInt32().ShouldBe(1);
        (await ChannelAsync(caller, peer)).IsPinned.ShouldBeTrue();
    }

    [Fact]
    public async Task Patch_ArchivingAMutedChat_UnmutesIt()
    {
        var (caller, peer, _) = await ChatAsync();
        await PatchAsync(caller, peer, new { state = "muted" });

        var response = await PatchAsync(caller, peer, new { state = "archived" });

        (await StateAsync(response)).ShouldBe("archived");
        (await ChannelAsync(caller, peer)).State.ShouldBe(ChannelState.Archived);
    }

    [Fact]
    public async Task Patch_Active_ReactivatesAnArchivedChat()
    {
        var (caller, peer, _) = await ChatAsync();
        await PatchAsync(caller, peer, new { state = "archived" });

        var response = await PatchAsync(caller, peer, new { state = "active" });

        (await StateAsync(response)).ShouldBe("active");
        (await ChannelAsync(caller, peer)).State.ShouldBe(ChannelState.Active);
    }

    [Fact]
    public async Task Patch_WithNoFields_Returns400()
    {
        var (caller, peer, _) = await ChatAsync();

        (await PatchAsync(caller, peer, new { })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("Muted")]
    public async Task Patch_WithAnUnknownState_Returns400(string state)
    {
        var (caller, peer, _) = await ChatAsync();

        (await PatchAsync(caller, peer, new { state })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Patch_WithAWronglyTypedField_Returns400()
    {
        var (caller, peer, _) = await ChatAsync();

        (await PatchAsync(caller, peer, new { is_pinned = "yes" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Patch_WithAPeerThatIsNotAGuid_Returns400()
    {
        var (caller, _, _) = await ChatAsync();

        (await PatchAsync(caller, "test", new { is_pinned = true })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Patch_ForAChatYouAreNotIn_Returns404()
    {
        var (caller, _, _) = await ChatAsync();

        (await PatchAsync(caller, Guid.NewGuid().ToString(), new { is_pinned = true }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Patch_WithoutTheWritePermission_Returns403()
    {
        var (caller, peer, _) = await ChatAsync();

        (await PatchAsync(caller, peer, new { is_pinned = true }, [ChatPermissions.Read]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Patch_WithoutTheReadPermission_Returns403()
    {
        var (caller, peer, _) = await ChatAsync();

        (await PatchAsync(caller, peer, new { is_pinned = true }, [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Patch_PushesChannelUpdatedToEveryConnectionOfTheCaller()
    {
        var (caller, peer, conversationId) = await ChatAsync();
        await using var callerPhone = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(caller));
        await using var callerLaptop = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(caller));
        await using var peerConnection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(peer));
        var phoneReceived = Receive(callerPhone);
        var laptopReceived = Receive(callerLaptop);
        var peerReceived = Receive(peerConnection);
        await fixture.WaitForUserSubscribersAsync(caller, hosts: 1);
        await fixture.WaitForUserSubscribersAsync(peer, hosts: 1);

        (await PatchAsync(caller, peer, new { state = "archived" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var expected = new ChannelUpdatedNotification(conversationId, peer, "archived", false, null, 1);
        (await phoneReceived.WaitAsync(ReceiveTimeout)).ShouldBe(expected);
        (await laptopReceived.WaitAsync(ReceiveTimeout)).ShouldBe(expected);
        await Task.Delay(SilenceWindow);
        peerReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_WhenThePushFails_StillReturns200AndSaves()
    {
        var (caller, peer, _) = await ChatAsync();
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IHubContext<ChatHub, IChatClient>, ThrowingChatHubContext>()));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(caller));

        var response = await client.PatchAsJsonAsync($"/v1/chat/channels/{peer}", new { is_pinned = true });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ChannelAsync(caller, peer)).IsPinned.ShouldBeTrue();
    }

    private async Task<(string Caller, string Peer, string ConversationId)> ChatAsync()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(caller, peer);
        await fixture.Seed.MessageAsync(conversationId, peer);
        return (caller, peer, conversationId);
    }

    private async Task<HttpResponseMessage> PatchAsync(
        string caller, string peer, object body, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.PatchAsJsonAsync($"/v1/chat/channels/{peer}", body);
    }

    private static async Task<string?> StateAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("state").GetString();
    }

    private async Task<UserChannelDocument> ChannelAsync(string caller, string peer)
    {
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        var result = await fixture.Factory.Services.GetRequiredService<GetChannel>()(
            session, new GetChannelParameters(caller, peer), CancellationToken.None);
        return result.ShouldBeOfType<GetChannelResult.Success>().Channel;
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
