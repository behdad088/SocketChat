using Chat.Api.Authentication;
using Chat.Api.Features;
using Chat.Api.Redis;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Microsoft.AspNetCore.Authorization;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private static readonly EditMessageRequestValidator EditMessageValidator = new();
    private static readonly DeleteMessageRequestValidator DeleteMessageValidator = new();

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task EditMessage(EditMessageRequest request)
    {
        await ValidateAsync(EditMessageValidator, request);
        var conversation = await LoadTargetAsync(request.ConversationId, request.MessageId);
        var editorId = CallerId;

        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => editMessage(
                session,
                new EditMessageParameters(request.MessageId, editorId, request.Content, timeProvider.GetUtcNow()),
                Context.ConnectionAborted),
            Context.ConnectionAborted);

        switch (attempt)
        {
            case WriteAttempt<EditMessageResult>.Saved { Value: EditMessageResult.Applied }:
                await PushMessageUpdatedAsync(conversation, request.MessageId);
                return;
            case WriteAttempt<EditMessageResult>.Saved { Value: var result }:
                throw HubErrors.Of(result switch
                {
                    EditMessageResult.NotAllowed => HubErrors.NotAllowed,
                    EditMessageResult.Deleted => HubErrors.Deleted,
                    EditMessageResult.Expired => HubErrors.Expired,
                    _ => HubErrors.NotFound
                });
            default:
                throw HubErrors.Of(HubErrors.Conflict);
        }
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task DeleteMessage(DeleteMessageRequest request)
    {
        await ValidateAsync(DeleteMessageValidator, request);
        var conversation = await LoadTargetAsync(request.ConversationId, request.MessageId);
        var deleterId = CallerId;

        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => deleteMessage(
                session,
                new DeleteMessageParameters(request.MessageId, deleterId, timeProvider.GetUtcNow()),
                Context.ConnectionAborted),
            Context.ConnectionAborted);

        switch (attempt)
        {
            case WriteAttempt<DeleteMessageResult>.Saved { Value: DeleteMessageResult.Applied }:
                await PushMessageUpdatedAsync(conversation, request.MessageId);
                return;
            case WriteAttempt<DeleteMessageResult>.Saved { Value: DeleteMessageResult.Ignored }:
                return;
            case WriteAttempt<DeleteMessageResult>.Saved { Value: var result }:
                throw HubErrors.Of(result switch
                {
                    DeleteMessageResult.NotAllowed => HubErrors.NotAllowed,
                    DeleteMessageResult.Expired => HubErrors.Expired,
                    _ => HubErrors.NotFound
                });
            default:
                throw HubErrors.Of(HubErrors.Conflict);
        }
    }

    private async Task<ConversationDocument> LoadTargetAsync(string conversationId, string messageId)
    {
        var ct = Context.ConnectionAborted;
        await using var session = store.QuerySession();
        var conversation = await session.LoadAsync<ConversationDocument>(conversationId, ct);
        if (conversation is null || !conversation.Participants.Contains(CallerId))
            throw HubErrors.Of(HubErrors.NotFound);

        var message = await session.LoadAsync<MessageDocument>(messageId, ct);
        if (message is not null)
            return message.ConversationId == conversationId ? conversation : throw HubErrors.Of(HubErrors.NotFound);

        bool isPending;
        try
        {
            isPending = await pendingCache.IsPendingAsync(conversationId, messageId);
        }
        catch (PendingCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not check pending message {MessageId}", messageId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        throw HubErrors.Of(isPending ? HubErrors.NotSavedYet : HubErrors.NotFound);
    }

    private async Task PushMessageUpdatedAsync(ConversationDocument conversation, string messageId)
    {
        try
        {
            await using var session = store.QuerySession();
            var message = await session.LoadAsync<MessageDocument>(messageId, Context.ConnectionAborted);
            if (message is not null)
                await Clients.Users(conversation.Participants).MessageUpdated(ChatMessageNotification.From(message));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push MessageUpdated for message {MessageId}", messageId);
        }
    }
}
