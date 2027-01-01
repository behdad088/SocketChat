using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
using Marten;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private enum MessageState
    {
        Saved,
        Call,
        Pending,
        Missing
    }

    private async Task<MessageState> FindMessageAsync(
        IQuerySession session, string conversationId, string messageId, CancellationToken ct)
    {
        var (message, isDown) = await TryLoadMessageAsync(session, messageId, ct);
        if (message is not null)
            return SavedState(message, conversationId);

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

        if (isPending)
            return MessageState.Pending;

        // The message can be saved, and its pending entry removed, between the first load and the pending check.
        (var saved, isDown) = await TryLoadMessageAsync(session, messageId, ct);
        if (isDown)
            throw HubErrors.Of(HubErrors.Unavailable);

        return saved is null ? MessageState.Missing : SavedState(saved, conversationId);
    }

    private static MessageState SavedState(MessageDocument message, string conversationId) =>
        message.ConversationId != conversationId ? MessageState.Missing
        : message.Kind == MessageKinds.Call ? MessageState.Call
        : MessageState.Saved;

    private async Task<(MessageDocument? Message, bool IsDown)> TryLoadMessageAsync(
        IQuerySession session, string messageId, CancellationToken ct)
    {
        if (_databaseDown)
            return (null, true);

        try
        {
            return (await session.LoadAsync<MessageDocument>(messageId, ct), false);
        }
        catch (Exception exception) when (ConsumerRetryOptions.IsOutage(exception))
        {
            _databaseDown = true;
            logger.LogWarning(exception, "Could not load message {MessageId}", messageId);
            return (null, true);
        }
    }
}
