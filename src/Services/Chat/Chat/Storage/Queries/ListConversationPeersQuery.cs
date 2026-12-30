using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record ListConversationPeersParameters(string UserId);

public delegate Task<IReadOnlyList<string>> ListConversationPeers(
    IQuerySession session,
    ListConversationPeersParameters parameters,
    CancellationToken ct);

public class ListConversationPeersQuery
{
    public async Task<IReadOnlyList<string>> Execute(
        IQuerySession session,
        ListConversationPeersParameters parameters,
        CancellationToken ct)
    {
        return await session.Query<UserChannelDocument>()
            .Where(channel => channel.UserId == parameters.UserId && channel.LastMessageId != null)
            .Select(channel => channel.PeerUserId)
            .ToListAsync(ct);
    }
}
