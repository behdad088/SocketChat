using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record FindProfileByEmailParameters(string Email);

public delegate Task<ProfileDocument?> FindProfileByEmail(
    IQuerySession session,
    FindProfileByEmailParameters parameters,
    CancellationToken ct);

public class FindProfileByEmailQuery
{
    public async Task<ProfileDocument?> Execute(
        IQuerySession session,
        FindProfileByEmailParameters parameters,
        CancellationToken ct)
    {
        var email = parameters.Email.Trim().ToLowerInvariant();
        return await session.Query<ProfileDocument>()
            .Where(profile => !profile.IsDeleted && profile.Email.ToLower() == email && profile.EmailConfirmed != false)
            .FirstOrDefaultAsync(ct);
    }
}
