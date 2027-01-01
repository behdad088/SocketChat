using Chat.IntegrationTests.Infrastructure;
using Chat.Storage;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using JasperFx;
using static Chat.IntegrationTests.Infrastructure.TestConversations;

namespace Chat.IntegrationTests.Storage.Commands;

[Collection(StorageCollection.Name)]
public class PersistMessageCommandTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Persist_NewMessage_StoresItAndUpdatesTheConversationAndBothChannels()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);

        var result = await fixture.PersistAsync(chat, chat.UserId, messageId, content: "hello test");

        result.ShouldBeOfType<PersistMessageResult.Persisted>();
        var message = await fixture.LoadAsync<MessageDocument>(messageId);
        message.ShouldBe(new MessageDocument
        {
            Id = messageId,
            ConversationId = chat.ConversationId,
            SenderId = chat.UserId,
            Content = "hello test",
            CreatedAt = Start.AddMinutes(1),
            Version = 1
        });
        var conversation = await fixture.LoadAsync<ConversationDocument>(chat.ConversationId);
        conversation!.LastMessageId.ShouldBe(messageId);
        conversation.LastMessageAt.ShouldBe(Start.AddMinutes(1));
        foreach (var channel in new[]
                 {
                     await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId),
                     await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)
                 })
        {
            channel.LastMessageId.ShouldBe(messageId);
            channel.LastMessageAt.ShouldBe(Start.AddMinutes(1));
            channel.LatestMessageBody.ShouldBe("hello test");
        }
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
        (await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId)).TotalUnreadMessages.ShouldBe(0);
    }

    [Fact]
    public async Task Persist_SameMessageTwice_IsADuplicateAndCountedOnce()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var result = await fixture.PersistAsync(chat, chat.UserId, messageId);

        result.ShouldBeOfType<PersistMessageResult.Duplicate>();
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
    }

    [Fact]
    public async Task Persist_RedeliveredWhileTheFirstIsSaving_IsRejectedAndRolledBack()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        await using var slow = fixture.Store.LightweightSession();
        await new PersistMessageCommand().Execute(
            slow,
            new PersistMessageParameters(messageId, chat.ConversationId, chat.UserId, "test", null, Start.AddMinutes(1)),
            CancellationToken.None);

        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var conflict = await Should.ThrowAsync<Exception>(() => slow.SaveChangesAsync());
        conflict.IsWriteConflict().ShouldBeTrue();
        (await fixture.PersistAsync(chat, chat.UserId, messageId)).ShouldBeOfType<PersistMessageResult.Duplicate>();
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(1);
    }

    [Fact]
    public async Task Persist_OlderMessageAfterANewerOne_KeepsTheNewerAsLatestAndCountsBoth()
    {
        var chat = await fixture.StartConversationAsync();
        var older = MessageIdAt(1);
        var newer = MessageIdAt(2);

        await fixture.PersistAsync(chat, chat.UserId, newer, content: "newer");
        await fixture.PersistAsync(chat, chat.UserId, older, content: "older");

        (await fixture.LoadAsync<ConversationDocument>(chat.ConversationId))!.LastMessageId.ShouldBe(newer);
        var recipientChannel = await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId);
        recipientChannel.LastMessageId.ShouldBe(newer);
        recipientChannel.LatestMessageBody.ShouldBe("newer");
        recipientChannel.TotalUnreadMessages.ShouldBe(2);
    }

    [Fact]
    public async Task Persist_AMessageTheRecipientAlreadyRead_IsNotCountedAsUnread()
    {
        var chat = await fixture.StartConversationAsync();
        var readWhilePending = MessageIdAt(1);
        await using (var session = fixture.Store.LightweightSession())
        {
            await new MarkChannelReadCommand().Execute(
                session, new MarkChannelReadParameters(chat.PeerUserId, chat.UserId, readWhilePending), CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await fixture.PersistAsync(chat, chat.UserId, readWhilePending);

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(0);
    }

    [Fact]
    public async Task Persist_IntoAnArchivedChat_MovesItBackToTheMainListAndKeepsMuted()
    {
        var chat = await fixture.StartConversationAsync();
        await using (var session = fixture.Store.LightweightSession())
        {
            var preferences = new SetChannelPreferencesCommand();
            await preferences.Execute(
                session, new SetChannelPreferencesParameters(chat.PeerUserId, chat.UserId, ChannelState.Archived, null),
                CancellationToken.None);
            await preferences.Execute(
                session, new SetChannelPreferencesParameters(chat.UserId, chat.PeerUserId, ChannelState.Muted, null),
                CancellationToken.None);
            await session.SaveChangesAsync();
        }

        await fixture.PersistAsync(chat, chat.UserId, MessageIdAt(1));

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).State.ShouldBe(ChannelState.Active);
        (await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId)).State.ShouldBe(ChannelState.Muted);
    }

    [Fact]
    public async Task Persist_LongContent_KeepsTheWholeMessageAndA200CharacterPreview()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);
        var content = new string('t', 199) + string.Concat(Enumerable.Repeat("👍", 10));

        await fixture.PersistAsync(chat, chat.UserId, messageId, content);

        (await fixture.LoadAsync<MessageDocument>(messageId))!.Content.ShouldBe(content);
        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).LatestMessageBody
            .ShouldBe(new string('t', 199) + "👍");
    }

    [Fact]
    public async Task Persist_UnknownConversation_ReturnsNotFound()
    {
        var chat = new TestConversation(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Ulid.NewUlid().ToString());
        var messageId = MessageIdAt(1);

        var result = await fixture.PersistAsync(chat, chat.UserId, messageId);

        result.ShouldBeOfType<PersistMessageResult.NotFound>();
        (await fixture.LoadAsync<MessageDocument>(messageId)).ShouldBeNull();
    }

    [Fact]
    public async Task Persist_BySomeoneOutsideTheConversation_ReturnsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);

        var result = await fixture.PersistAsync(chat, Guid.NewGuid().ToString(), messageId);

        result.ShouldBeOfType<PersistMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId)).ShouldBeNull();
    }

    [Fact]
    public async Task Persist_ToADeletedRecipient_ReturnsNotAllowed()
    {
        var chat = await fixture.StartConversationAsync();
        await using (var session = fixture.Store.LightweightSession())
        {
            session.Store(new ProfileDocument
            {
                Id = chat.PeerUserId, Username = string.Empty, Email = string.Empty, IsDeleted = true, Version = 1
            });
            await session.SaveChangesAsync();
        }

        var messageId = MessageIdAt(1);

        var result = await fixture.PersistAsync(chat, chat.UserId, messageId);

        result.ShouldBeOfType<PersistMessageResult.NotAllowed>();
        (await fixture.LoadAsync<MessageDocument>(messageId)).ShouldBeNull();
    }

    [Fact]
    public async Task Persist_ManyMessagesConcurrentlyFromBothSides_EndsOnTheNewestAndCountsEachSide()
    {
        var chat = await fixture.StartConversationAsync();
        var messages = Enumerable.Range(1, 20)
            .Select(minute => (Id: MessageIdAt(minute), Sender: minute % 2 == 0 ? chat.UserId : chat.PeerUserId))
            .ToList();

        await Task.WhenAll(messages.OrderBy(_ => Random.Shared.Next()).Select(message =>
            fixture.SaveWithRetryAsync(session => new PersistMessageCommand().Execute(
                session,
                new PersistMessageParameters(
                    message.Id, chat.ConversationId, message.Sender, "test", null, Ulid.Parse(message.Id).Time),
                CancellationToken.None))));

        var newest = messages[^1].Id;
        (await fixture.LoadAsync<ConversationDocument>(chat.ConversationId))!.LastMessageId.ShouldBe(newest);
        var userChannel = await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId);
        var peerChannel = await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId);
        userChannel.LastMessageId.ShouldBe(newest);
        peerChannel.LastMessageId.ShouldBe(newest);
        userChannel.TotalUnreadMessages.ShouldBe(10);
        peerChannel.TotalUnreadMessages.ShouldBe(10);
    }

    [Fact]
    public async Task Persist_CallEntry_StoresTheKindAndCall()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);

        var result = await fixture.PersistCallAsync(chat, chat.UserId, messageId, CallOutcomes.Completed, 252);

        result.ShouldBeOfType<PersistMessageResult.Persisted>();
        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Kind.ShouldBe(MessageKinds.Call);
        message.Content.ShouldBe("");
        message.Call.ShouldBe(new CallRecord
        {
            CallId = "call-" + messageId, Outcome = CallOutcomes.Completed, DurationSeconds = 252
        });
    }

    [Fact]
    public async Task Persist_CallEntry_SetsTheLatestCallOnBothChannels()
    {
        var chat = await fixture.StartConversationAsync();

        await fixture.PersistCallAsync(chat, chat.UserId, MessageIdAt(1), CallOutcomes.Missed);

        var expected = new CallPreview { CallerId = chat.UserId, Outcome = CallOutcomes.Missed, DurationSeconds = null };
        foreach (var channel in new[]
                 {
                     await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId),
                     await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)
                 })
        {
            channel.LatestCall.ShouldBe(expected);
            channel.LatestMessageBody.ShouldBe("");
        }
    }

    [Theory]
    [InlineData(CallOutcomes.Missed, 1)]
    [InlineData(CallOutcomes.Busy, 1)]
    [InlineData(CallOutcomes.Completed, 0)]
    [InlineData(CallOutcomes.Declined, 0)]
    [InlineData(CallOutcomes.Failed, 0)]
    public async Task Persist_CallEntry_CountsUnreadOnlyWhenMissedOrBusy(string outcome, int unread)
    {
        var chat = await fixture.StartConversationAsync();

        await fixture.PersistCallAsync(chat, chat.UserId, MessageIdAt(1), outcome);

        (await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)).TotalUnreadMessages.ShouldBe(unread);
        (await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId)).TotalUnreadMessages.ShouldBe(0);
    }

    [Fact]
    public async Task Persist_TextAfterACall_ClearsTheLatestCall()
    {
        var chat = await fixture.StartConversationAsync();
        await fixture.PersistCallAsync(chat, chat.UserId, MessageIdAt(1), CallOutcomes.Missed);

        await fixture.PersistAsync(chat, chat.PeerUserId, MessageIdAt(2));

        foreach (var channel in new[]
                 {
                     await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId),
                     await fixture.LoadChannelAsync(chat.PeerUserId, chat.UserId)
                 })
        {
            channel.LatestCall.ShouldBeNull();
            channel.LatestMessageBody.ShouldBe("test");
        }
    }

    [Fact]
    public async Task Persist_OlderCallAfterANewerText_KeepsTheTextPreview()
    {
        var chat = await fixture.StartConversationAsync();
        var olderCall = MessageIdAt(1);
        await fixture.PersistAsync(chat, chat.PeerUserId, MessageIdAt(2));

        await fixture.PersistCallAsync(chat, chat.UserId, olderCall, CallOutcomes.Missed);

        var channel = await fixture.LoadChannelAsync(chat.UserId, chat.PeerUserId);
        channel.LatestCall.ShouldBeNull();
        channel.LatestMessageBody.ShouldBe("test");
    }

    [Fact]
    public async Task Persist_TextMessage_LeavesKindNull()
    {
        var chat = await fixture.StartConversationAsync();
        var messageId = MessageIdAt(1);

        await fixture.PersistAsync(chat, chat.UserId, messageId);

        var message = (await fixture.LoadAsync<MessageDocument>(messageId))!;
        message.Kind.ShouldBeNull();
        message.Call.ShouldBeNull();
    }
}
