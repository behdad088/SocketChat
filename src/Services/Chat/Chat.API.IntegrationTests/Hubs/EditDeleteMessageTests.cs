using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Commands;
using Marten;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Hubs;

[Collection(ChatApiCollection.Name)]
public class EditDeleteMessageTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<string, Func<EditMessageRequest, EditMessageRequest>> InvalidEdits = new()
    {
        ["lowercase conversation id"] = request => request with { ConversationId = request.ConversationId.ToLowerInvariant() },
        ["lowercase message id"] = request => request with { MessageId = request.MessageId.ToLowerInvariant() },
        ["blank content"] = request => request with { Content = "   " },
        ["content over 4000 characters"] = request => request with { Content = new string('a', 4001) },
        ["content with a NUL character"] = request => request with { Content = "te\0st" }
    };

    public static IEnumerable<object[]> InvalidEditNames => InvalidEdits.Keys.Select(name => new object[] { name });

    [Fact]
    public async Task Edit_SavesAndPushesMessageUpdatedToBoth()
    {
        await using var chat = await fixture.ChatAsync();
        await using var bystander = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var senderReceived = Updated(chat.SenderConnection);
        var recipientReceived = Updated(chat.RecipientConnection);
        var bystanderReceived = Updated(bystander);

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"));

        foreach (var received in new[] { senderReceived, recipientReceived })
        {
            var notification = await received.WaitAsync(ReceiveTimeout);
            notification.Id.ShouldBe(messageId);
            notification.Content.ShouldBe("test edited");
            notification.IsEdited.ShouldBeTrue();
            notification.RevisionId.ShouldNotBeNull();
        }

        await Task.Delay(SilenceWindow);
        bystanderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_SavesAndPushesMessageUpdatedToBoth()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var senderReceived = Updated(chat.SenderConnection);
        var recipientReceived = Updated(chat.RecipientConnection);

        await DeleteAsync(chat.SenderConnection, new DeleteMessageRequest(chat.ConversationId, messageId));

        foreach (var received in new[] { senderReceived, recipientReceived })
        {
            var notification = await received.WaitAsync(ReceiveTimeout);
            notification.Id.ShouldBe(messageId);
            notification.IsDeleted.ShouldBeTrue();
            notification.Content.ShouldBe("");
            notification.DeletedAt.ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task Edit_WhenTheEditorDisconnectsAfterTheSave_StillPushesToThePeer()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        var recipientReceived = Updated(chat.RecipientConnection);
        fixture.Faults.AfterMessageCommit(messageId, chat.SenderConnection.StopAndAwaitAbortAsync);

        await Task.WhenAny(
            EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited")));

        (await recipientReceived.WaitAsync(ReceiveTimeout)).Content.ShouldBe("test edited");
    }

    [Fact]
    public async Task Delete_Again_SucceedsAndPushesNothing()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await fixture.Seed.DeleteMessageAsync(messageId, chat.Sender);
        var recipientReceived = Updated(chat.RecipientConnection);

        await DeleteAsync(chat.SenderConnection, new DeleteMessageRequest(chat.ConversationId, messageId));

        await Task.Delay(SilenceWindow);
        recipientReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Edit_ByThePeer_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await EditAsync(chat.RecipientConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Delete_ByThePeer_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await DeleteAsync(chat.RecipientConnection, new DeleteMessageRequest(chat.ConversationId, messageId))
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Edit_CallEntry_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var entryId = await fixture.Seed.CallEntryAsync(chat.ConversationId, chat.Sender, "completed", 10);

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, entryId, "test edited"))
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Delete_CallEntry_FailsNotAllowed()
    {
        await using var chat = await fixture.ChatAsync();
        var entryId = await fixture.Seed.CallEntryAsync(chat.ConversationId, chat.Sender, "completed", 10);

        await DeleteAsync(chat.SenderConnection, new DeleteMessageRequest(chat.ConversationId, entryId))
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Edit_AfterFifteenMinutes_FailsExpired()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(
            chat.ConversationId, chat.Sender, createdAt: DateTimeOffset.UtcNow.AddMinutes(-16));

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.Expired);
    }

    [Fact]
    public async Task Delete_AfterFifteenMinutes_FailsExpired()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(
            chat.ConversationId, chat.Sender, createdAt: DateTimeOffset.UtcNow.AddMinutes(-16));

        await DeleteAsync(chat.SenderConnection, new DeleteMessageRequest(chat.ConversationId, messageId))
            .ShouldFailWithAsync(HubErrors.Expired);
    }

    [Fact]
    public async Task Edit_OfADeletedMessage_FailsDeleted()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await fixture.Seed.DeleteMessageAsync(messageId, chat.Sender);

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.Deleted);
    }

    [Fact]
    public async Task Edit_WithTheWrongConversation_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        var otherConversation = await fixture.Seed.ConversationAsync(chat.Sender, await fixture.Seed.ProfileAsync());
        var messageId = await fixture.Seed.MessageAsync(otherConversation, chat.Sender);

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Edit_InAConversationYouAreNotIn_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();
        await using var outsider = await fixture.ConnectUserAsync(await fixture.Seed.ProfileAsync());
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await EditAsync(outsider, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Edit_OfAPendingMessage_FailsNotSavedYet()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = Ulid.NewUlid().ToString();
        await fixture.Factory.Services.GetRequiredService<IPendingMessageCache>().AddAsync(new MessageCreatedEvent(
            messageId, chat.ConversationId, chat.Sender, chat.Recipient, "test", null, DateTimeOffset.UtcNow));

        await EditAsync(chat.SenderConnection, new EditMessageRequest(chat.ConversationId, messageId, "test edited"))
            .ShouldFailWithAsync(HubErrors.NotSavedYet);
    }

    [Fact]
    public async Task Delete_OfAPendingMessage_FailsNotSavedYet()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = Ulid.NewUlid().ToString();
        await fixture.Factory.Services.GetRequiredService<IPendingMessageCache>().AddAsync(new MessageCreatedEvent(
            messageId, chat.ConversationId, chat.Sender, chat.Recipient, "test", null, DateTimeOffset.UtcNow));

        await DeleteAsync(chat.SenderConnection, new DeleteMessageRequest(chat.ConversationId, messageId))
            .ShouldFailWithAsync(HubErrors.NotSavedYet);
    }

    [Fact]
    public async Task Edit_OfAMessageSavedWhileItIsLookedUp_Applies()
    {
        await using var chat = await fixture.ChatAsync();
        var now = DateTimeOffset.UtcNow;
        var createdAt = now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMillisecond));
        var message = new MessageCreatedEvent(
            Ulid.NewUlid(createdAt).ToString(), chat.ConversationId, chat.Sender, chat.Recipient, "test", null,
            createdAt);
        var cache = fixture.Factory.Services.GetRequiredService<IPendingMessageCache>();
        await cache.AddAsync(message);
        // Between the hub's database load and its pending check, the message is saved and its entry removed.
        fixture.Faults.BeforeIsPending(chat.ConversationId, async () =>
        {
            await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
            await fixture.Factory.Services.GetRequiredService<PersistMessage>()(session,
                new PersistMessageParameters(message.MessageId, chat.ConversationId, chat.Sender, "test", null, createdAt),
                CancellationToken.None);
            await session.SaveChangesAsync();
            await cache.RemoveAsync(chat.ConversationId, message.MessageId);
        });
        var received = Updated(chat.RecipientConnection);

        await EditAsync(chat.SenderConnection,
            new EditMessageRequest(chat.ConversationId, message.MessageId, "test edited"));

        (await received.WaitAsync(ReceiveTimeout)).Content.ShouldBe("test edited");
    }

    [Fact]
    public async Task Edit_OfAnUnknownMessage_FailsNotFound()
    {
        await using var chat = await fixture.ChatAsync();

        await EditAsync(chat.SenderConnection,
                new EditMessageRequest(chat.ConversationId, Ulid.NewUlid().ToString(), "test edited"))
            .ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Theory]
    [MemberData(nameof(InvalidEditNames))]
    public async Task Edit_WithAnInvalidRequest_FailsInvalid(string invalidEdit)
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);

        await EditAsync(chat.SenderConnection,
                InvalidEdits[invalidEdit](new EditMessageRequest(chat.ConversationId, messageId, "test edited")))
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Edit_WithoutTheWritePermission_IsRefused()
    {
        await using var chat = await fixture.ChatAsync();
        var messageId = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Sender);
        await using var readOnly = await fixture.ConnectAsync(
            fixture.Factory, TestTokens.Create(chat.Sender, permissions: [ChatPermissions.Read]));

        var exception = await Should.ThrowAsync<HubException>(
            EditAsync(readOnly, new EditMessageRequest(chat.ConversationId, messageId, "test edited")));

        exception.Message.ShouldContain("unauthorized");
    }

    private static Task EditAsync(HubConnection connection, EditMessageRequest request) =>
        connection.InvokeAsync(nameof(ChatHub.EditMessage), request);

    private static Task DeleteAsync(HubConnection connection, DeleteMessageRequest request) =>
        connection.InvokeAsync(nameof(ChatHub.DeleteMessage), request);

    private static Task<ChatMessageNotification> Updated(HubConnection connection) =>
        connection.Receive<ChatMessageNotification>(nameof(IChatClient.MessageUpdated));
}
