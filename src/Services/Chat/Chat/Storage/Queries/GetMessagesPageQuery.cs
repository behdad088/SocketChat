using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record GetMessagesPageParameters(string ConversationId, string? Before, int Limit);

public record GetMessagesPageResult(IReadOnlyList<MessageDocument> Messages, string? Next);

public delegate Task<GetMessagesPageResult> GetMessagesPage(
    IQuerySession session,
    GetMessagesPageParameters parameters,
    CancellationToken ct);

public class GetMessagesPageQuery
{
    public async Task<GetMessagesPageResult> Execute(
        IQuerySession session,
        GetMessagesPageParameters parameters,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parameters.Limit);

        IQueryable<MessageDocument> messages = session.Query<MessageDocument>()
            .Where(message => message.ConversationId == parameters.ConversationId);
        if (parameters.Before is { } before)
            messages = messages.Where(message => message.Id.CompareTo(before) < 0);

        var page = await messages
            .OrderByDescending(message => message.Id)
            .Take(parameters.Limit + 1)
            .ToListAsync(ct);

        return page.Count <= parameters.Limit
            ? new GetMessagesPageResult(page, null)
            : new GetMessagesPageResult(page.Take(parameters.Limit).ToList(), page[parameters.Limit - 1].Id);
    }
}
