using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record GetUserSettingsParameters(IReadOnlyList<string> UserIds);

public delegate Task<IReadOnlyDictionary<string, UserSettingsDocument>> GetUserSettings(
    IQuerySession session,
    GetUserSettingsParameters parameters,
    CancellationToken ct);

public class GetUserSettingsQuery
{
    public async Task<IReadOnlyDictionary<string, UserSettingsDocument>> Execute(
        IQuerySession session,
        GetUserSettingsParameters parameters,
        CancellationToken ct)
    {
        if (parameters.UserIds.Count == 0)
            return new Dictionary<string, UserSettingsDocument>();

        var settings = await session.LoadManyAsync<UserSettingsDocument>(ct, parameters.UserIds.Distinct());
        return settings.ToDictionary(document => document.Id);
    }
}
