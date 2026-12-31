using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Documents;
using Marten;

namespace Chat.Api.Hubs;

public sealed partial class ChatHub
{
    // Null when the conversation doesn't exist. The cache answers while Postgres is down; a conversation it has
    // never seen then fails as unavailable.
    private async Task<IReadOnlyList<string>?> FindParticipantsAsync(
        IQuerySession session, string conversationId, CancellationToken ct)
    {
        try
        {
            if (await membershipCache.GetAsync(conversationId) is { } cached)
                return cached;
        }
        catch (MembershipCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not read the participants of {ConversationId}", conversationId);
        }

        ConversationDocument? conversation;
        try
        {
            conversation = await session.LoadAsync<ConversationDocument>(conversationId, ct);
        }
        catch (Exception exception) when (ConsumerRetryOptions.IsOutage(exception))
        {
            logger.LogWarning(exception, "Could not load conversation {ConversationId}", conversationId);
            throw HubErrors.Of(HubErrors.Unavailable);
        }

        if (conversation is null)
            return null;

        await TryCacheParticipantsAsync(conversation);
        return conversation.Participants;
    }

    private async Task TryCacheParticipantsAsync(ConversationDocument conversation)
    {
        try
        {
            await membershipCache.SetAsync(conversation.Id, conversation.Participants);
        }
        catch (MembershipCacheUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not cache the participants of {ConversationId}", conversation.Id);
        }
    }
}
