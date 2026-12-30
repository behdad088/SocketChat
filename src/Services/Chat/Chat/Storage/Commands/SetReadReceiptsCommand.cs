using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record SetReadReceiptsParameters(string UserId, bool ReadReceipts);

public abstract record SetReadReceiptsResult
{
    public record Applied : SetReadReceiptsResult;

    public record Unchanged : SetReadReceiptsResult;
}

public delegate Task<SetReadReceiptsResult> SetReadReceipts(
    IDocumentSession session,
    SetReadReceiptsParameters parameters,
    CancellationToken ct);

public class SetReadReceiptsCommand
{
    public async Task<SetReadReceiptsResult> Execute(
        IDocumentSession session,
        SetReadReceiptsParameters parameters,
        CancellationToken ct)
    {
        var settings = await session.LoadAsync<UserSettingsDocument>(parameters.UserId, ct)
                       ?? new UserSettingsDocument { Id = parameters.UserId };
        if (settings.ReadReceipts == parameters.ReadReceipts)
            return new SetReadReceiptsResult.Unchanged();

        // Version 0 is a document that isn't stored yet; a concurrent insert fails as a duplicate.
        var updated = settings with { ReadReceipts = parameters.ReadReceipts };
        if (settings.Version == 0)
            session.Insert(updated);
        else
            session.UpdateRevision(updated, settings.Version + 1);

        return new SetReadReceiptsResult.Applied();
    }
}
