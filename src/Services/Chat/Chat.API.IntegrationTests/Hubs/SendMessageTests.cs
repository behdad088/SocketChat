using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Api.Redis;
using Chat.Storage.Commands;
using Marten;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.Hubs;

[Collection(ChatApiCollection.Name)]
public class SendMessageTests(ChatApiFixture fixture)
{
    private const string CreatedExchange = "chat.message.created";

    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<string, Func<SendMessageRequest, SendMessageRequest>> InvalidRequests = new()
    {
        ["lowercase conversation id"] = request => request with { ConversationId = request.ConversationId.ToLowerInvariant() },
        ["blank content"] = request => request with { Content = "   " },
        ["content over 4000 characters"] = request => request with { Content = new string('a', 4001) },
        ["content with a NUL character"] = request => request with { Content = "te\0st" },
        ["lowercase replied to"] = request => request with { RepliedTo = Ulid.NewUlid().ToString().ToLowerInvariant() },
        ["empty correlation id"] = request => request with { CorrelationId = "" },
        ["correlation id with a space"] = request => request with { CorrelationId = "has space" },
        ["correlation id over 64 characters"] = request => request with { CorrelationId = new string('a', 65) }
    };

    public static IEnumerable<object[]> InvalidRequestNames => InvalidRequests.Keys.Select(name => new object[] { name });

    private IPendingMessageCache Cache => fixture.Factory.Services.GetRequiredService<IPendingMessageCache>();

    [Fact]
    public async Task Send_ReturnsTheIdAndTime_AndReachesBothParticipantsEverywhere()
    {
        await using var chat = await ChatAsync();
        await using var secondSender = await ConnectAsync(chat.Sender);
        await using var bystander = await ConnectAsync(await fixture.Seed.ProfileAsync());
        var senderReceived = Receive(chat.SenderConnection);
        var secondSenderReceived = Receive(secondSender);
        var recipientReceived = Receive(chat.RecipientConnection);
        var bystanderReceived = Receive(bystander);

        var result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId, content: "test"));

        Ulid.TryParse(result.MessageId, out var ulid).ShouldBeTrue();
        ulid.ToString().ShouldBe(result.MessageId);
        ulid.Time.ShouldBe(result.CreatedAt);
        foreach (var received in new[] { senderReceived, secondSenderReceived, recipientReceived })
        {
            var notification = await received.WaitAsync(ReceiveTimeout);
            notification.Id.ShouldBe(result.MessageId);
            notification.ConversationId.ShouldBe(chat.ConversationId);
            notification.SenderId.ShouldBe(chat.Sender);
            notification.Content.ShouldBe("test");
            notification.CreatedAt.ShouldBe(result.CreatedAt);
            notification.RevisionId.ShouldBeNull();
            notification.Reactions.ShouldBeEmpty();
            notification.IsEdited.ShouldBeFalse();
            notification.IsDeleted.ShouldBeFalse();
        }

        await Task.Delay(SilenceWindow);
        bystanderReceived.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Send_PublishesMessageCreatedWithTheRecipient()
    {
        await using var chat = await ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);

        var result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId, content: "test"));

        using var json = await fixture.Broker.ReadJsonAsync(queue);
        var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(result.MessageId);
        data.GetProperty("conversation_id").GetString().ShouldBe(chat.ConversationId);
        data.GetProperty("sender_id").GetString().ShouldBe(chat.Sender);
        data.GetProperty("recipient_id").GetString().ShouldBe(chat.Recipient);
        data.GetProperty("content").GetString().ShouldBe("test");
    }

    [Fact]
    public async Task Send_AddsThePendingEntry()
    {
        await using var chat = await ChatAsync();

        var result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        (await Cache.ListAsync(chat.ConversationId)).Select(message => message.MessageId).ShouldContain(result.MessageId);
    }

    [Fact]
    public async Task Send_TwiceWithOneCorrelationId_ReturnsOneIdAndPublishesItTwice()
    {
        await using var chat = await ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        var first = Request(chat.ConversationId, content: "test 1");

        var firstResult = await SendAsync(chat.SenderConnection, first);
        var secondResult = await SendAsync(chat.SenderConnection, first with { Content = "test 2" });

        secondResult.ShouldBe(firstResult);
        for (var i = 0; i < 2; i++)
        {
            using var json = await fixture.Broker.ReadJsonAsync(queue);
            var data = json.ShouldNotBeNull().RootElement.GetProperty("data");
            data.GetProperty("message_id").GetString().ShouldBe(firstResult.MessageId);
            data.GetProperty("content").GetString().ShouldBe("test 1");
        }
    }

    [Fact]
    public async Task Send_TwiceAtOnceWithOneCorrelationId_ReturnsOneId()
    {
        await using var chat = await ChatAsync();
        await using var secondSender = await ConnectAsync(chat.Sender);
        var request = Request(chat.ConversationId);

        var results = await Task.WhenAll(SendAsync(chat.SenderConnection, request), SendAsync(secondSender, request));

        results[1].ShouldBe(results[0]);
    }

    [Fact]
    public async Task Send_WithACorrelationIdUsedInAnotherConversation_FailsInvalid()
    {
        await using var chat = await ChatAsync();
        var otherConversation = await fixture.Seed.ConversationAsync(chat.Sender, await fixture.Seed.ProfileAsync());
        var request = Request(chat.ConversationId);
        await SendAsync(chat.SenderConnection, request);

        await SendAsync(chat.SenderConnection, request with { ConversationId = otherConversation })
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Send_ToADeletedAccount_FailsNotAllowed()
    {
        await using var chat = await ChatAsync();
        await fixture.Seed.DeleteProfileAsync(chat.Recipient);

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Send_ToAPeerWithoutAProfile_Succeeds()
    {
        var sender = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(sender, Guid.NewGuid().ToString());
        await using var connection = await ConnectAsync(sender);

        var result = await SendAsync(connection, Request(conversationId));

        result.MessageId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Send_ToAConversationYouAreNotIn_FailsNotFound()
    {
        await using var chat = await ChatAsync();
        await using var outsider = await ConnectAsync(await fixture.Seed.ProfileAsync());

        await SendAsync(outsider, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Send_ToAnUnknownConversation_FailsNotFound()
    {
        await using var connection = await ConnectAsync(await fixture.Seed.ProfileAsync());

        await SendAsync(connection, Request(Ulid.NewUlid().ToString())).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Send_WhenTheDatabaseIsDown_StaysPendingForACachedConversation()
    {
        await using var chat = await ChatAsync();
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);

        SendMessageResult result;
        using (fixture.Faults.FailDatabase())
            result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        using var json = await fixture.Broker.ReadJsonAsync(queue);
        json.ShouldNotBeNull().RootElement.GetProperty("data").GetProperty("message_id").GetString()
            .ShouldBe(result.MessageId);
        (await Cache.IsPendingAsync(chat.ConversationId, result.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_WhenTheDatabaseIsDown_AndTheConversationIsNotCached_FailsUnavailable()
    {
        await using var chat = await ChatAsync();

        using (fixture.Faults.FailDatabase())
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId))
                .ShouldFailWithAsync(HubErrors.Unavailable);
    }

    [Fact]
    public async Task Send_FromANonParticipant_WithACachedConversation_FailsNotFound()
    {
        await using var chat = await ChatAsync();
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        await using var outsider = await ConnectAsync(await fixture.Seed.ProfileAsync());

        using (fixture.Faults.FailDatabase())
            await SendAsync(outsider, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.NotFound);
    }

    [Fact]
    public async Task Send_WhenTheDatabaseIsDown_ReplyingToAPendingMessage_Succeeds()
    {
        await using var chat = await ChatAsync();
        var target = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        SendMessageResult result;
        using (fixture.Faults.FailDatabase())
            result = await SendAsync(
                chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target.MessageId });

        result.MessageId.ShouldNotBe(target.MessageId);
    }

    [Fact]
    public async Task Send_WhenTheDatabaseIsDown_ChecksItOncePerSend()
    {
        await using var chat = await ChatAsync();
        var target = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        using (fixture.Faults.FailDatabase())
        {
            fixture.Faults.ClearRefusedCommands();
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target.MessageId });
        }

        var refused = fixture.Faults.RefusedCommands;
        refused.ShouldContain(sql => sql.Contains("mt_doc_profiledocument"));
        refused.ShouldNotContain(sql => sql.Contains("mt_doc_messagedocument"));
    }

    [Fact]
    public async Task Send_AfterTheDatabaseRecovers_ChecksItAgain()
    {
        await using var chat = await ChatAsync();
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        using (fixture.Faults.FailDatabase())
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        await fixture.Seed.DeleteProfileAsync(chat.Recipient);

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Send_WhenTheDatabaseIsDown_ReplyingToASavedMessage_FailsUnavailable()
    {
        await using var chat = await ChatAsync();
        var target = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Recipient);
        await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        using (fixture.Faults.FailDatabase())
            await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target })
                .ShouldFailWithAsync(HubErrors.Unavailable);
    }

    [Fact]
    public async Task Send_AfterAPublishFailure_ResendPublishesTheSameId()
    {
        await using var chat = await ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        var request = Request(chat.ConversationId);
        fixture.Faults.FailPublish(chat.ConversationId);

        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        var reservedId = await ReservedMessageIdAsync(chat.Sender, request.CorrelationId);
        (await Cache.IsPendingAsync(chat.ConversationId, reservedId)).ShouldBeFalse();
        fixture.Faults.Clear(chat.ConversationId);
        var result = await SendAsync(chat.SenderConnection, request);
        result.MessageId.ShouldBe(reservedId);
        using var json = await fixture.Broker.ReadJsonAsync(queue);
        json.ShouldNotBeNull().RootElement.GetProperty("data").GetProperty("message_id").GetString()
            .ShouldBe(reservedId);
        await Task.Delay(SilenceWindow);
        (await fixture.Broker.CountMessagesAsync(queue)).ShouldBe(0u);
    }

    [Fact]
    public async Task Send_WhenTheSenderDisconnectsDuringThePublish_StillPublishesAndKeepsItPending()
    {
        await using var chat = await ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        fixture.Faults.BeforePublish(chat.ConversationId, chat.SenderConnection.StopAndAwaitAbortAsync);

        await Task.WhenAny(SendAsync(chat.SenderConnection, Request(chat.ConversationId)));

        using var json = await fixture.Broker.ReadJsonAsync(queue);
        var messageId = json.ShouldNotBeNull().RootElement.GetProperty("data").GetProperty("message_id").GetString()!;
        (await Cache.IsPendingAsync(chat.ConversationId, messageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_AResendWhosePublishFails_KeepsAnEntryAnEarlierAttemptPublished()
    {
        await using var chat = await ChatAsync();
        var request = Request(chat.ConversationId);
        var first = await SendAsync(chat.SenderConnection, request);
        fixture.Faults.FailPublish(chat.ConversationId);

        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        (await Cache.IsPendingAsync(chat.ConversationId, first.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_AResendWhosePublishFailsLikeTheFirst_RemovesThePendingEntry()
    {
        await using var chat = await ChatAsync();
        var request = Request(chat.ConversationId);
        fixture.Faults.FailPublish(chat.ConversationId);
        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        var messageId = await ReservedMessageIdAsync(chat.Sender, request.CorrelationId);
        (await Cache.IsPendingAsync(chat.ConversationId, messageId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Send_WhenAResendPublishesWhileTheFirstPublishHangs_KeepsThePendingEntry()
    {
        await using var chat = await ChatAsync();
        await using var other = await ConnectAsync(chat.Sender);
        var request = Request(chat.ConversationId);
        var resent = new TaskCompletionSource<SendMessageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Faults.BeforePublish(chat.ConversationId, async _ =>
        {
            resent.SetResult(await SendAsync(other, request));
            throw new TimeoutException("test");
        });

        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        var messageId = (await resent.Task).MessageId;
        (await Cache.IsPendingAsync(chat.ConversationId, messageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_WhenAResendFailsWhileTheFirstAttemptIsPublishing_KeepsThePendingEntry()
    {
        await using var chat = await ChatAsync();
        await using var other = await ConnectAsync(chat.Sender);
        var request = Request(chat.ConversationId);
        fixture.Faults.BeforePublish(chat.ConversationId, async _ =>
        {
            fixture.Faults.FailPublish(chat.ConversationId);
            await SendAsync(other, request).ShouldFailWithAsync(HubErrors.Unavailable);
            fixture.Faults.Clear(chat.ConversationId);
        });

        var first = await SendAsync(chat.SenderConnection, request);

        (await Cache.IsPendingAsync(chat.ConversationId, first.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_AResendAfterTheMessageWasSavedAndDeleted_PublishesAndPushesNothing()
    {
        await using var chat = await ChatAsync();
        var request = Request(chat.ConversationId, content: "test");
        var first = await SendAsync(chat.SenderConnection, request);
        await using (var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession())
        {
            await fixture.Factory.Services.GetRequiredService<PersistMessage>()(session,
                new PersistMessageParameters(first.MessageId, chat.ConversationId, chat.Sender, "test", null,
                    first.CreatedAt),
                CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await Cache.RemoveAsync(chat.ConversationId, first.MessageId);
        await fixture.Seed.DeleteMessageAsync(first.MessageId, chat.Sender);
        await using var recipientLater = await ConnectAsync(chat.Recipient);
        var recipientReceived = Receive(recipientLater);
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);

        var resent = await SendAsync(chat.SenderConnection, request);

        resent.ShouldBe(first);
        await Task.Delay(SilenceWindow);
        recipientReceived.IsCompleted.ShouldBeFalse();
        (await fixture.Broker.CountMessagesAsync(queue)).ShouldBe(0u);
        (await Cache.IsPendingAsync(chat.ConversationId, first.MessageId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Send_WhenTheCacheFails_FailsUnavailable()
    {
        await using var chat = await ChatAsync();
        var queue = await fixture.Broker.BindQueueAsync(CreatedExchange);
        fixture.Faults.FailPendingCache(chat.ConversationId);

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId)).ShouldFailWithAsync(HubErrors.Unavailable);

        await Task.Delay(SilenceWindow);
        (await fixture.Broker.CountMessagesAsync(queue)).ShouldBe(0u);
    }

    [Fact]
    public async Task Send_ReplyingToASavedMessage_Succeeds()
    {
        await using var chat = await ChatAsync();
        var target = await fixture.Seed.MessageAsync(chat.ConversationId, chat.Recipient);

        var result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target });

        result.MessageId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Send_ReplyingToAPendingMessage_Succeeds()
    {
        await using var chat = await ChatAsync();
        var target = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));

        var result = await SendAsync(
            chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target.MessageId });

        result.MessageId.ShouldNotBe(target.MessageId);
    }

    [Fact]
    public async Task Send_AResentReplyWhoseTargetLeftTheCache_SendsTheReservedMessage()
    {
        await using var chat = await ChatAsync();
        var target = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        var reply = Request(chat.ConversationId) with { RepliedTo = target.MessageId };
        var first = await SendAsync(chat.SenderConnection, reply);
        await Cache.RemoveAsync(chat.ConversationId, target.MessageId);
        await Cache.RemoveAsync(chat.ConversationId, first.MessageId);

        var resent = await SendAsync(chat.SenderConnection, reply);

        resent.ShouldBe(first);
        (await Cache.IsPendingAsync(chat.ConversationId, first.MessageId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_WhenTheReservationExpiresDuringAReplyResend_SendsTheReservedMessage()
    {
        await using var chat = await ChatAsync();
        var otherConversation = await fixture.Seed.ConversationAsync(chat.Sender, await fixture.Seed.ProfileAsync());
        var foreignTarget = await fixture.Seed.MessageAsync(otherConversation, chat.Sender);
        var request = Request(chat.ConversationId);
        var first = await SendAsync(chat.SenderConnection, request);
        fixture.Faults.AfterCorrelationLookup(request.CorrelationId, async () =>
        {
            await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
            await redis.GetDatabase()
                .KeyDeleteAsync(PendingMessageCache.CorrelationKey(chat.Sender, request.CorrelationId));
        });

        var resent = await SendAsync(chat.SenderConnection, request with { RepliedTo = foreignTarget });

        resent.ShouldBe(first);
        var pending = (await Cache.ListAsync(chat.ConversationId)).ShouldHaveSingleItem();
        pending.MessageId.ShouldBe(first.MessageId);
        pending.RepliedTo.ShouldBeNull();
    }

    [Fact]
    public async Task Send_ReplyingToACallEntry_IsNotAllowed()
    {
        await using var chat = await ChatAsync();
        var target = await fixture.Seed.CallEntryAsync(chat.ConversationId, chat.Recipient, "missed");

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target })
            .ShouldFailWithAsync(HubErrors.NotAllowed);
    }

    [Fact]
    public async Task Send_ReplyingToAMessageOfAnotherConversation_FailsInvalid()
    {
        await using var chat = await ChatAsync();
        var otherConversation = await fixture.Seed.ConversationAsync(chat.Sender, await fixture.Seed.ProfileAsync());
        var target = await fixture.Seed.MessageAsync(otherConversation, chat.Sender);

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target })
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Send_ReplyingToAPendingMessageOfAnotherConversation_FailsInvalid()
    {
        await using var chat = await ChatAsync();
        await using var other = await ChatAsync();
        var target = await SendAsync(other.SenderConnection, Request(other.ConversationId));

        await SendAsync(chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = target.MessageId })
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Send_ReplyingToAnUnknownMessage_FailsInvalid()
    {
        await using var chat = await ChatAsync();

        await SendAsync(
                chat.SenderConnection, Request(chat.ConversationId) with { RepliedTo = Ulid.NewUlid().ToString() })
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Send_AReplyWhenTheReservationLookupFails_FailsUnavailable()
    {
        await using var chat = await ChatAsync();
        var target = await SendAsync(chat.SenderConnection, Request(chat.ConversationId));
        var reply = Request(chat.ConversationId) with { RepliedTo = target.MessageId };
        fixture.Faults.FailCorrelationLookup(reply.CorrelationId);

        await SendAsync(chat.SenderConnection, reply).ShouldFailWithAsync(HubErrors.Unavailable);
    }

    [Fact]
    public async Task Send_WhenTheAddTimesOutAfterReachingTheCache_LeavesNothingPending()
    {
        await using var chat = await ChatAsync();
        var request = Request(chat.ConversationId);
        fixture.Faults.FailAfterAdd(chat.ConversationId);

        await SendAsync(chat.SenderConnection, request).ShouldFailWithAsync(HubErrors.Unavailable);

        var messageId = await ReservedMessageIdAsync(chat.Sender, request.CorrelationId);
        (await Cache.IsPendingAsync(chat.ConversationId, messageId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Send_WithoutTheWritePermission_IsRefused()
    {
        await using var chat = await ChatAsync();
        await using var readOnly = await fixture.ConnectAsync(
            fixture.Factory, TestTokens.Create(chat.Sender, permissions: [ChatPermissions.Read]));

        var exception = await Should.ThrowAsync<HubException>(SendAsync(readOnly, Request(chat.ConversationId)));

        exception.Message.ShouldContain("unauthorized");
    }

    [Theory]
    [MemberData(nameof(InvalidRequestNames))]
    public async Task Send_WithAnInvalidRequest_FailsInvalid(string invalidRequest)
    {
        await using var chat = await ChatAsync();

        await SendAsync(chat.SenderConnection, InvalidRequests[invalidRequest](Request(chat.ConversationId)))
            .ShouldFailWithAsync(HubErrors.Invalid);
    }

    [Fact]
    public async Task Send_WithFourThousandCharacters_Succeeds()
    {
        await using var chat = await ChatAsync();

        var result = await SendAsync(chat.SenderConnection, Request(chat.ConversationId, content: new string('a', 4000)));

        result.MessageId.ShouldNotBeNullOrEmpty();
    }

    private static SendMessageRequest Request(string conversationId, string content = "test") =>
        new(conversationId, content, null, Guid.NewGuid().ToString("N"));

    private static Task<SendMessageResult> SendAsync(HubConnection connection, SendMessageRequest request) =>
        connection.InvokeAsync<SendMessageResult>(nameof(ChatHub.SendMessage), request);

    private async Task<string> ReservedMessageIdAsync(string sender, string correlationId)
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var stored = await redis.GetDatabase().StringGetAsync($"chat:correlation:{sender}:{correlationId}");
        using var json = JsonDocument.Parse(stored.ToString());
        return json.RootElement.GetProperty("message_id").GetString()!;
    }

    private Task<HubChat> ChatAsync() => fixture.ChatAsync();

    private Task<HubConnection> ConnectAsync(string userId) => fixture.ConnectUserAsync(userId);

    private static Task<ChatMessageNotification> Receive(HubConnection connection) =>
        connection.Receive<ChatMessageNotification>(nameof(IChatClient.MessageReceived));
}
