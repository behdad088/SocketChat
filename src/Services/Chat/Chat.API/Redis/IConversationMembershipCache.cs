namespace Chat.Api.Redis;

public interface IConversationMembershipCache
{
    // Null when the conversation is not cached.
    Task<IReadOnlyList<string>?> GetAsync(string conversationId);

    Task SetAsync(string conversationId, IReadOnlyList<string> participants);
}
