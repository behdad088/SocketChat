using Chat.Api.Redis;
using Chat.Storage.Documents;
using Marten;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    private enum MessageState
    {
        Saved,
        Pending,
        Missing
    }

    private async Task<MessageState> FindMessageAsync(
        IQuerySession session, string conversationId, string messageId, CancellationToken ct)
    {
        if (await session.LoadAsync<MessageDocument>(messageId, ct) is { } message)
            return message.ConversationId == conversationId ? MessageState.Saved : MessageState.Missing;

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
        return await session.LoadAsync<MessageDocument>(messageId, ct) is { } saved &&
               saved.ConversationId == conversationId
            ? MessageState.Saved
            : MessageState.Missing;
    }
}
