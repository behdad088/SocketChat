using Chat.Api.Authentication;
using Chat.Api.Features;
using Chat.Api.RateLimiting;
using Chat.Storage.Commands;
using Microsoft.AspNetCore.Authorization;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private static readonly SetReactionRequestValidator SetReactionValidator = new();
    private static readonly RemoveReactionRequestValidator RemoveReactionValidator = new();

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task SetReaction(SetReactionRequest request)
    {
        await ValidateAsync(SetReactionValidator, request);
        await TakeOrThrowAsync(RateLimitedAction.Edit);
        var conversation = await LoadTargetAsync(request.ConversationId, request.MessageId);
        var userId = CallerId;

        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => setReaction(
                session,
                new SetReactionParameters(request.MessageId, userId, request.Emoji, timeProvider.GetUtcNow()),
                Context.ConnectionAborted),
            Context.ConnectionAborted);

        switch (attempt)
        {
            case WriteAttempt<SetReactionResult>.Saved { Value: SetReactionResult.Applied }:
                await PushMessageUpdatedAsync(conversation, request.MessageId);
                return;
            case WriteAttempt<SetReactionResult>.Saved { Value: SetReactionResult.Ignored }:
                return;
            case WriteAttempt<SetReactionResult>.Saved { Value: SetReactionResult.Deleted }:
                throw HubErrors.Of(HubErrors.Deleted);
            case WriteAttempt<SetReactionResult>.Saved { Value: SetReactionResult.NotAllowed }:
                throw HubErrors.Of(HubErrors.NotAllowed);
            case WriteAttempt<SetReactionResult>.Saved:
                throw HubErrors.Of(HubErrors.NotFound);
            default:
                throw HubErrors.Of(HubErrors.Conflict);
        }
    }

    [Authorize(Policy = ChatPolicies.CanWrite)]
    public async Task RemoveReaction(RemoveReactionRequest request)
    {
        await ValidateAsync(RemoveReactionValidator, request);
        await TakeOrThrowAsync(RateLimitedAction.Edit);
        var conversation = await LoadTargetAsync(request.ConversationId, request.MessageId);
        var userId = CallerId;

        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => removeReaction(
                session, new RemoveReactionParameters(request.MessageId, userId), Context.ConnectionAborted),
            Context.ConnectionAborted);

        switch (attempt)
        {
            case WriteAttempt<RemoveReactionResult>.Saved { Value: RemoveReactionResult.Applied }:
                await PushMessageUpdatedAsync(conversation, request.MessageId);
                return;
            case WriteAttempt<RemoveReactionResult>.Saved { Value: RemoveReactionResult.Ignored }:
                return;
            case WriteAttempt<RemoveReactionResult>.Saved { Value: RemoveReactionResult.Deleted }:
                throw HubErrors.Of(HubErrors.Deleted);
            case WriteAttempt<RemoveReactionResult>.Saved:
                throw HubErrors.Of(HubErrors.NotFound);
            default:
                throw HubErrors.Of(HubErrors.Conflict);
        }
    }
}
