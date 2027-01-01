using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Chat.Messaging;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Hubs;

[Collection(ChatApiCollection.Name)]
public class ReactionTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task SetReaction_SavesAndPushesMessageUpdatedToBoth()
    {
        await using var chat = await fixture.ChatAsync();
        await using var bystander = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var senderReceived = Updated(chat.SenderConnection);
        var recipientReceived = Updated(chat.RecipientConnection);
        var bystanderReceived = Updated(bystander);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"));

        foreach (var received in new[] { senderReceived, recipientReceived })
        {
            var notification = await received.WaitAsync(ReceiveTimeout);
            notification.Id.ShouldBe(messageId);
            notification.Reactions.Count.ShouldBe(1);
            notification.Reactions[0].UserId.ShouldBe(chat.Recipient);
            notification.Reactions[0].Emoji.ShouldBe("👍");
        }

        await Task.Delay(SilenceWindow);
        bystanderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task SetReaction_OnAnOldMessage_Succeeds()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(
            chat.ConversationId, chat.Sender, createdAt: DateTimeOffset.UtcNow.AddDays(-1));
        var received = Updated(chat.SenderConnection);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"));

        (await received.WaitAsync(ReceiveTimeout)).Reactions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SetReaction_Again_SucceedsAndPushesNothing()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var request = new SetReactionRequest(chat.ConversationId, messageId, "👍");
        var first = Updated(chat.SenderConnection);
        await SetAsync(chat.RecipientConnection, request);
        await first.WaitAsync(ReceiveTimeout);
        await using var later = await fixture.ConnectUserAsync(chat.Sender);
        var second = Updated(later);

        await SetAsync(chat.RecipientConnection, request);

        await Task.Delay(SilenceWindow);
        second.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task SetReaction_ReplacesTheUsersEarlierReaction()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"));
        await using var later = await fixture.ConnectUserAsync(chat.Sender);
        var received = Updated(later);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "❤️"));

        var notification = await received.WaitAsync(ReceiveTimeout);
        notification.Reactions.Count.ShouldBe(1);
        notification.Reactions[0].Emoji.ShouldBe("❤️");
    }

    [Theory]
    [InlineData("👍🏽")]
    [InlineData("👨‍👩‍👧")]
    [InlineData("\U0001F469\U0001F3FB\u200D\u2764\uFE0F\u200D\U0001F48B\u200D\U0001F468\U0001F3FF")]
    [InlineData("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F")]
    public async Task SetReaction_WithAMultiCodePointEmoji_Succeeds(string emoji)
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var received = Updated(chat.SenderConnection);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, emoji));

        (await received.WaitAsync(ReceiveTimeout)).Reactions[0].Emoji.ShouldBe(emoji);
    }

    [Fact]
    public async Task RemoveReaction_RemovesItAndPushes()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"));
        await using var later = await fixture.ConnectUserAsync(chat.Sender);
        var received = Updated(later);

        await RemoveAsync(chat.RecipientConnection, new RemoveReactionRequest(chat.ConversationId, messageId));

        (await received.WaitAsync(ReceiveTimeout)).Reactions.ShouldBeEmpty();
    }

    [Fact]
    public async Task RemoveReaction_WithoutOne_SucceedsAndPushesNothing()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var received = Updated(chat.SenderConnection);

        await RemoveAsync(chat.RecipientConnection, new RemoveReactionRequest(chat.ConversationId, messageId));

        await Task.Delay(SilenceWindow);
        received.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task SetReaction_OnADeletedMessage_FailsDeleted()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await fixture.Seed.DeleteMessageAsync(messageId, chat.Sender);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"))
            .ShouldFailWithAsync(HubErrors.Deleted);
    }

    [Fact]
    public async Task SetReaction_OnACallEntry_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var entryId = await fixture.Seed.CallEntryAsync(chat.ConversationId, chat.Sender, "completed", 10);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, entryId, "👍"))
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task RemoveReaction_OnADeletedMessage_FailsDeleted()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"));
        await fixture.Seed.DeleteMessageAsync(messageId, chat.Sender);

        await RemoveAsync(chat.RecipientConnection, new RemoveReactionRequest(chat.ConversationId, messageId))
            .ShouldFailWithAsync(HubErrors.Deleted);
    }

    [Fact]
    public async Task SetReaction_OnAPendingMessage_FailsNotSavedYet()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = Ulid.NewUlid().ToString();
        await fixture.Factory.Services.GetRequiredService<IPendingMessageCache>().AddAsync(new MessageCreatedEvent(
            messageId, chat.ConversationId, chat.Sender, chat.Recipient, "test", null, DateTimeOffset.UtcNow));

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, "👍"))
            .ShouldFailWithAsync(HubErrors.NotSavedYet);
    }

    [Fact]
    public async Task SetReaction_InAConversationYouAreNotIn_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        await using var outsider = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await SetAsync(outsider, new SetReactionRequest(chat.ConversationId, messageId, "👍"))
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData("👍👍")]
    [InlineData("ab")]
    public async Task SetReaction_WithAnInvalidEmoji_FailsInvalid(string emoji)
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, emoji))
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task SetReaction_WithOneCharacterOver32CodeUnits_FailsInvalid()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        // One text element: a base letter carrying 32 combining acute accents, 33 UTF-16 code units.
        var emoji = "a" + new string('\u0301', 32);

        await SetAsync(chat.RecipientConnection, new SetReactionRequest(chat.ConversationId, messageId, emoji))
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task SetReaction_WithoutTheWritePermission_IsRefused()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await using var readOnly = await fixture.ConnectAsync(
            fixture.Factory, TestTokens.Create(chat.Recipient, permissions: [ChatPermissions.Read]));

        var exception = await Should.ThrowAsync<HubException>(
            SetAsync(readOnly, new SetReactionRequest(chat.ConversationId, messageId, "👍")));

        exception.Message.ShouldContain("unauthorized");
    }

    private static Task SetAsync(HubConnection connection, SetReactionRequest request) =>
        connection.InvokeAsync(nameof(ChatHub.SetReaction), request);

    private static Task RemoveAsync(HubConnection connection, RemoveReactionRequest request) =>
        connection.InvokeAsync(nameof(ChatHub.RemoveReaction), request);

    private static Task<ChatMessageNotification> Updated(HubConnection connection) =>
        connection.Receive<ChatMessageNotification>(nameof(IChatClient.MessageUpdated));
}
