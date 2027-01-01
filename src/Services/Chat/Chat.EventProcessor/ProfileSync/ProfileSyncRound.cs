using Chat.Storage.Commands;
using Chat.Storage.Queries;
using Marten;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.ProfileSync;

public interface IProfileSyncRound
{
    Task<ProfileSyncResult> RunAsync(CancellationToken ct);
}

public sealed record ProfileSyncResult(
    int Created, int Updated, int Erased, int Failed, int Diverged, bool EraseGuardTripped);

public sealed class ProfileSyncRound(
    IDocumentStore store,
    IServiceScopeFactory scopes,
    ListProfileVersions listProfileVersions,
    UpsertProfile upsertProfile,
    DeleteUserData deleteUserData,
    IOptions<ProfileSyncOptions> options,
    TimeProvider timeProvider,
    ILogger<ProfileSyncRound> logger) : IProfileSyncRound
{
    private const int QueryBatchSize = 100;

    // A sync erase means the user is gone from Identity for good (ids are never reused), so its tombstone takes
    // a version no late UserCreated or UserUpdated can beat.
    private const int EraseVersion = int.MaxValue;

    public async Task<ProfileSyncResult> RunAsync(CancellationToken ct)
    {
        // Chat is read before Identity: a profile written after this snapshot is never an erase candidate.
        Dictionary<string, ProfileVersion> chat;
        await using (var session = store.QuerySession())
            chat = (await listProfileVersions(session, ct)).ToDictionary(p => p.Id);

        // A typed HttpClient resolved once would keep its first handler, and with it stale DNS, for the process's life.
        await using var scope = scopes.CreateAsyncScope();
        var identityUsers = scope.ServiceProvider.GetRequiredService<IIdentityUsers>();

        // An incomplete list would make every unlisted profile an erase candidate.
        if (await ListIdentityAsync(identityUsers, ct) is not { } identity)
            return new ProfileSyncResult(0, 0, 0, 0, 0, false);

        var (created, updated, upsertFailures) = await UpsertDriftedAsync(identityUsers, chat, identity, ct);
        var diverged = ReportDiverged(chat, identity);

        var live = chat.Values.Where(p => !p.IsDeleted).ToList();
        var candidates = live.Where(p => !identity.ContainsKey(p.Id)).Select(p => p.Id).ToList();
        var guardTripped = EraseGuardTrips(candidates.Count, live.Count);
        var (erased, eraseFailures) = guardTripped ? (0, 0) : await EraseAsync(candidates, ct);

        var result = new ProfileSyncResult(
            created, updated, erased, upsertFailures + eraseFailures, diverged, guardTripped);
        Log(result, candidates.Count, live.Count);
        return result;
    }

    // Null when Identity's paging comes back to a cursor it already returned.
    private async Task<Dictionary<string, int>?> ListIdentityAsync(IIdentityUsers identityUsers, CancellationToken ct)
    {
        var versions = new Dictionary<string, int>();
        var seen = new HashSet<string>();
        string? after = null;
        do
        {
            var page = await identityUsers.ListAsync(after, ct);
            foreach (var user in page.Users)
                versions[user.Id] = user.Version;
            if (page.Next is not null && !seen.Add(page.Next))
            {
                logger.LogWarning("Profile sync stopped: Identity returned the cursor {Cursor} again", page.Next);
                return null;
            }

            after = page.Next;
        } while (after is not null);

        return versions;
    }

    private async Task<(int Created, int Updated, int Failed)> UpsertDriftedAsync(
        IIdentityUsers identityUsers,
        Dictionary<string, ProfileVersion> chat,
        Dictionary<string, int> identity,
        CancellationToken ct)
    {
        var drifted = identity
            .Where(user => !chat.TryGetValue(user.Key, out var stored) || (!stored.IsDeleted && stored.Version < user.Value))
            .Select(user => user.Key)
            .ToList();

        var (created, updated, failed) = (0, 0, 0);
        foreach (var batch in drifted.Chunk(QueryBatchSize))
        {
            foreach (var record in await identityUsers.QueryAsync(batch, ct))
            {
                var applied = await TryWriteAsync(record.Id, async (session, token) => await upsertProfile(
                    session,
                    new UpsertProfileParameters(
                        record.Id,
                        record.Username,
                        record.Email,
                        record.Name,
                        record.LastName,
                        record.ProfilePicture,
                        record.Version,
                        record.EmailConfirmed),
                    token) is UpsertProfileResult.Applied, ct);

                if (applied is null)
                    failed++;
                else if (applied.Value && chat.ContainsKey(record.Id))
                    updated++;
                else if (applied.Value)
                    created++;
            }
        }

        return (created, updated, failed);
    }

    // Only possible when Identity reuses an id, as its seeder does for alice and bob after a delete or a wipe of
    // Identity alone. The versions can't say which side is right, so the round leaves these alone.
    private int ReportDiverged(Dictionary<string, ProfileVersion> chat, Dictionary<string, int> identity)
    {
        var diverged = identity
            .Where(user => chat.TryGetValue(user.Key, out var stored) && (stored.IsDeleted || stored.Version > user.Value))
            .Select(user => user.Key)
            .ToList();

        if (diverged.Count > 0)
            logger.LogWarning(
                "Profile sync can't repair users {UserIds}: Chat holds a tombstone or a newer version than Identity; " +
                "locally, docker compose down -v starts both services clean",
                diverged);

        return diverged.Count;
    }

    private bool EraseGuardTrips(int candidates, int live)
    {
        var settings = options.Value;
        return candidates > settings.EraseGuardMinimum && candidates * 100L > live * (long)settings.EraseGuardPercent;
    }

    private async Task<(int Erased, int Failed)> EraseAsync(List<string> candidates, CancellationToken ct)
    {
        var (erased, failed) = (0, 0);
        var now = timeProvider.GetUtcNow();
        foreach (var id in candidates)
        {
            var applied = await TryWriteAsync(id, async (session, token) =>
                await deleteUserData(session, new DeleteUserDataParameters(id, EraseVersion, now), token)
                    is DeleteUserDataResult.Applied, ct);

            if (applied is null)
                failed++;
            else if (applied.Value)
                erased++;
        }

        return (erased, failed);
    }

    private async Task<bool?> TryWriteAsync(
        string userId,
        Func<IDocumentSession, CancellationToken, Task<bool>> write,
        CancellationToken ct)
    {
        try
        {
            await using var session = store.LightweightSession();
            var applied = await write(session, ct);
            await session.SaveChangesAsync(ct);
            return applied;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Profile sync could not write user {UserId}", userId);
            return null;
        }
    }

    private void Log(ProfileSyncResult result, int candidates, int live)
    {
        if (result.EraseGuardTripped)
            logger.LogError(
                "Profile sync refused to erase {Candidates} of {Live} live profiles; Identity's list may be incomplete",
                candidates,
                live);

        var level = result is { Created: 0, Updated: 0, Erased: 0, Failed: 0, Diverged: 0 } ? LogLevel.Debug : LogLevel.Information;
        logger.Log(
            level,
            "Profile sync created {Created}, updated {Updated}, erased {Erased}, failed {Failed}",
            result.Created,
            result.Updated,
            result.Erased,
            result.Failed);
    }
}
