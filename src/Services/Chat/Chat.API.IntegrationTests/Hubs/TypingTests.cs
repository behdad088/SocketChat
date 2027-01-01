using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Hubs;

[Collection(ChatApiCollection.Name)]
public class TypingTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Typing_ReachesThePeer()
    {
        await using var chat = await fixture.ChatAsync();
        var received = Typed(chat.RecipientConnection);

        await TypingAsync(chat.SenderConnection, chat.ConversationId, true);

        var notification = await received.WaitAsync(ReceiveTimeout);
        notification.ConversationId.ShouldBe(chat.ConversationId);
        notification.UserId.ShouldBe(chat.Sender);
        notification.IsTyping.ShouldBeTrue();
    }

    [Fact]
    public async Task Typing_Stopped_ReachesThePeerAsNotTyping()
    {
        await using var chat = await fixture.ChatAsync();
        var received = Typed(chat.RecipientConnection);

        await TypingAsync(chat.SenderConnection, chat.ConversationId, false);

        (await received.WaitAsync(ReceiveTimeout)).IsTyping.ShouldBeFalse();
    }

    [Fact]
    public async Task Typing_IsNotSentToTheCallerOrABystander()
    {
        await using var chat = await fixture.ChatAsync();
        await using var callerOther = await fixture.ConnectUserAsync(chat.Sender);
        await using var bystander = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var senderSeen = Typed(chat.SenderConnection);
        var otherSeen = Typed(callerOther);
        var bystanderSeen = Typed(bystander);
        var peer = Typed(chat.RecipientConnection);

        await TypingAsync(chat.SenderConnection, chat.ConversationId, true);
        await peer.WaitAsync(ReceiveTimeout);

        await Task.Delay(SilenceWindow);
        senderSeen.IsCompleted.ShouldBeFalse();
        otherSeen.IsCompleted.ShouldBeFalse();
        bystanderSeen.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Typing_FromANonParticipant_IsDroppedSilently()
    {
        await using var chat = await fixture.ChatAsync();
        await using var outsider = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var peer = Typed(chat.RecipientConnection);

        await TypingAsync(outsider, chat.ConversationId, true);

        await Task.Delay(SilenceWindow);
        peer.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Typing_InAnUnknownConversation_IsDroppedSilently()
    {
        await using var chat = await fixture.ChatAsync();

        await Should.NotThrowAsync(() => TypingAsync(chat.SenderConnection, Ulid.NewUlid().ToString(), true));
    }

    [Fact]
    public async Task Typing_WithAnInvalidConversationId_FailsInvalid()
    {
        await using var chat = await fixture.ChatAsync();

        await TypingAsync(chat.SenderConnection, "not-a-ulid", true).ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Typing_WhenTheDatabaseIsDown_UsesTheCachedMembership()
    {
        await using var chat = await fixture.ChatAsync();
        var first = Typed(chat.RecipientConnection);
        await TypingAsync(chat.SenderConnection, chat.ConversationId, true);
        await first.WaitAsync(ReceiveTimeout);
        var second = Typed(chat.RecipientConnection);

        using (fixture.Faults.FailDatabase())
            await TypingAsync(chat.SenderConnection, chat.ConversationId, false);

        (await second.WaitAsync(ReceiveTimeout)).IsTyping.ShouldBeFalse();
    }

    [Fact]
    public async Task Typing_WhenTheDatabaseIsDown_AndTheConversationIsNotCached_IsDroppedSilently()
    {
        await using var chat = await fixture.ChatAsync();

        using (fixture.Faults.FailDatabase())
            await Should.NotThrowAsync(() => TypingAsync(chat.SenderConnection, chat.ConversationId, true));
    }

    [Fact]
    public async Task Typing_WhenThePushFails_CompletesWithoutAnError()
    {
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<HubLifetimeManager<ChatHub>, ThrowingTypingLifetimeManager>()));
        await using var chat = await fixture.ChatAsync(host);

        await Should.NotThrowAsync(() => TypingAsync(chat.SenderConnection, chat.ConversationId, true));
    }

    private static Task TypingAsync(HubConnection connection, string conversationId, bool isTyping) =>
        connection.InvokeAsync(nameof(ChatHub.Typing), new TypingRequest(conversationId, isTyping));

    private static Task<TypingNotification> Typed(HubConnection connection) =>
        connection.Receive<TypingNotification>(nameof(IChatClient.TypingChanged));
}
