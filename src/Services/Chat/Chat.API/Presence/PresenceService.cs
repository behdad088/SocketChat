using Chat.Storage.Commands;
using Marten;
using Microsoft.Extensions.Options;

namespace Chat.Api.Presence;

public sealed class PresenceService(
    IPresenceStore presenceStore,
    ConnectionRegistry registry,
    PresenceAnnouncer announcer,
    IDocumentStore documentStore,
    SetLastOnline setLastOnline,
    TimeProvider timeProvider,
    IOptions<PresenceOptions> options,
    ILogger<PresenceService> logger) : BackgroundService
{
    private PresenceOptions Options => options.Value;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        RunEveryAsync(Options.HeartbeatInterval, HeartbeatAsync, stoppingToken),
        RunEveryAsync(Options.SweepInterval, SweepAsync, stoppingToken));

    private async Task HeartbeatAsync(CancellationToken ct)
    {
        foreach (var userId in await presenceStore.RefreshAsync(registry.Snapshot()))
            await AnnounceAsync(userId, true, null, ct);
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        await presenceStore.ExpireConnectionsAsync(Options.SweepBatchSize);
        foreach (var offline in await presenceStore.TakeDueOfflineAsync(Options.SweepBatchSize))
        {
            await SaveLastOnlineAsync(offline, ct);
            await AnnounceAsync(offline.UserId, false, offline.LastOnline, ct);

            // A reconnect that landed after the offline check announced "online" before this "offline".
            if (await IsOnlineAsync(offline.UserId))
                await AnnounceAsync(offline.UserId, true, null, ct);
        }
    }

    private async Task SaveLastOnlineAsync(DueOffline offline, CancellationToken ct)
    {
        try
        {
            await using var session = documentStore.LightweightSession();
            setLastOnline(session, new SetLastOnlineParameters(offline.UserId, offline.LastOnline));
            await session.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not save when user {UserId} was last online", offline.UserId);
        }
    }

    private async Task AnnounceAsync(string userId, bool isOnline, DateTimeOffset? lastOnline, CancellationToken ct)
    {
        try
        {
            await announcer.AnnounceAsync(userId, isOnline, lastOnline, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception, "Could not tell peers user {UserId} is online: {IsOnline}", userId, isOnline);
        }
    }

    private async Task<bool> IsOnlineAsync(string userId)
    {
        try
        {
            return (await presenceStore.OnlineAmongAsync([userId])).Contains(userId);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not recheck presence of user {UserId}", userId);
            return false;
        }
    }

    private async Task RunEveryAsync(TimeSpan interval, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    await work(ct);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(exception, "Presence {Work} failed", work.Method.Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }
}
