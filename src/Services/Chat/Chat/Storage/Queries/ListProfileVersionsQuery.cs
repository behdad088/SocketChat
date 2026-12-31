using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record ProfileVersion(string Id, int Version, bool IsDeleted);

public delegate Task<IReadOnlyList<ProfileVersion>> ListProfileVersions(IQuerySession session, CancellationToken ct);

public class ListProfileVersionsQuery
{
    public async Task<IReadOnlyList<ProfileVersion>> Execute(IQuerySession session, CancellationToken ct) =>
        await session.Query<ProfileDocument>()
            .Select(profile => new ProfileVersion(profile.Id, profile.Version, profile.IsDeleted))
            .ToListAsync(ct);
}
