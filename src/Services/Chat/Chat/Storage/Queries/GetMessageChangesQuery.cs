using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record MessageCheckpoint(string ConversationId, string LastSeenId, string? LastSeenRevisionId);

public record GetMessageChangesParameters(IReadOnlyList<MessageCheckpoint> Checkpoints, int Limit);

public record ConversationChanges(
    string ConversationId,
    IReadOnlyList<MessageDocument> NewMessages,
    IReadOnlyList<MessageDocument> ChangedMessages,
    bool IsComplete);

public delegate Task<IReadOnlyList<ConversationChanges>> GetMessageChanges(
    IQuerySession session,
    GetMessageChangesParameters parameters,
    CancellationToken ct);

public class GetMessageChangesQuery
{
    // Ids and revision ids are minted before they are saved, and saves can finish out of order, so a
    // checkpoint can pass a change that is saved later. Re-reading the last minute catches it.
    public static readonly TimeSpan SafetyWindow = TimeSpan.FromSeconds(60);

    public async Task<IReadOnlyList<ConversationChanges>> Execute(
        IQuerySession session,
        GetMessageChangesParameters parameters,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parameters.Limit);
        if (parameters.Checkpoints.Count == 0)
            return [];

        var batch = session.CreateBatchQuery();
        var queries = parameters.Checkpoints.Select(checkpoint =>
        {
            var since = Rewind(checkpoint.LastSeenId);
            var revisionsSince = checkpoint.LastSeenRevisionId is null ? null : Rewind(checkpoint.LastSeenRevisionId);

            var newMessages = batch.Query<MessageDocument>()
                .Where(message => message.ConversationId == checkpoint.ConversationId &&
                                  message.Id.CompareTo(since) > 0)
                .OrderBy(message => message.Id)
                .Take(parameters.Limit + 1)
                .ToList();

            var changedMessages = revisionsSince is null
                ? batch.Query<MessageDocument>()
                    .Where(message => message.ConversationId == checkpoint.ConversationId &&
                                      message.Id.CompareTo(since) <= 0 &&
                                      message.RevisionId != null)
                    .OrderBy(message => message.RevisionId)
                    .Take(parameters.Limit + 1)
                    .ToList()
                : batch.Query<MessageDocument>()
                    .Where(message => message.ConversationId == checkpoint.ConversationId &&
                                      message.Id.CompareTo(since) <= 0 &&
                                      message.RevisionId!.CompareTo(revisionsSince) > 0)
                    .OrderBy(message => message.RevisionId)
                    .Take(parameters.Limit + 1)
                    .ToList();

            return (checkpoint.ConversationId, NewMessages: newMessages, ChangedMessages: changedMessages);
        }).ToList();

        await batch.Execute(ct);

        var changes = new List<ConversationChanges>();
        foreach (var query in queries)
        {
            var newMessages = await query.NewMessages;
            var changedMessages = await query.ChangedMessages;
            changes.Add(new ConversationChanges(
                query.ConversationId,
                newMessages.Take(parameters.Limit).ToList(),
                changedMessages.Take(parameters.Limit).ToList(),
                IsComplete: newMessages.Count <= parameters.Limit && changedMessages.Count <= parameters.Limit));
        }

        return changes;
    }

    private static string Rewind(string checkpoint)
    {
        if (!Ulid.TryParse(checkpoint, out var ulid) || ulid.ToString() != checkpoint)
            throw new ArgumentException("Checkpoints must be uppercase ULIDs.", nameof(checkpoint));

        // Ulid keeps only the low 48 bits of a time before 1970, which turns it into one near the maximum.
        var since = ulid.Time - SafetyWindow;
        return Ulid.NewUlid(since < DateTimeOffset.UnixEpoch ? DateTimeOffset.UnixEpoch : since, new byte[10])
            .ToString();
    }
}
