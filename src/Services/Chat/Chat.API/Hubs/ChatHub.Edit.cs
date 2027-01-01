using Chat.Api.Authentication;
using Chat.Api.Features;
using Chat.Api.RateLimiting;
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
        await TakeOrThrowAsync(RateLimitedAction.Edit);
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
        await TakeOrThrowAsync(RateLimitedAction.Edit);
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

        return await FindMessageAsync(session, conversationId, messageId, ct) switch
        {
            MessageState.Saved or MessageState.Call => conversation,
            MessageState.Pending => throw HubErrors.Of(HubErrors.NotSavedYet),
            _ => throw HubErrors.Of(HubErrors.NotFound)
        };
    }

    private async Task PushMessageUpdatedAsync(ConversationDocument conversation, string messageId)
    {
        try
        {
            // The change is saved by now, so the caller disconnecting must not keep it from the other participant.
            await using var session = store.QuerySession();
            var message = await session.LoadAsync<MessageDocument>(messageId, CancellationToken.None);
            if (message is not null)
                await Clients.Users(conversation.Participants).MessageUpdated(ChatMessageNotification.From(message));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not push MessageUpdated for message {MessageId}", messageId);
        }
    }
}
