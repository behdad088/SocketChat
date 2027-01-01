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
    IEnumerable<IConnectionLossListener> lossListeners,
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

    public async Task SweepAsync(CancellationToken ct)
    {
        for (var batch = 0; batch < Options.SweepMaxBatches; batch++)
        {
            var expired = await presenceStore.ExpireConnectionsAsync(Options.SweepBatchSize);
            foreach (var connection in expired)
                await ReportLostAsync(connection, ct);
            if (expired.Count < Options.SweepBatchSize)
                break;
        }

        for (var batch = 0; batch < Options.SweepMaxBatches; batch++)
        {
            var due = await presenceStore.TakeDueOfflineAsync(Options.SweepBatchSize);
            await Parallel.ForEachAsync(
                due,
                new ParallelOptions { MaxDegreeOfParallelism = Options.SweepParallelism, CancellationToken = ct },
                async (offline, token) => await GoOfflineAsync(offline, token));
            if (due.Count < Options.SweepBatchSize)
                break;
        }
    }

    // An offline check whose announcement fails stays claimed and comes due again. A failed LastOnline save doesn't
    // hold it back: a check kept after peers heard "offline" would stop a reconnect from announcing "online".
    private async Task GoOfflineAsync(DueOffline offline, CancellationToken ct)
    {
        await SaveLastOnlineAsync(offline, ct);
        if (!await AnnounceAsync(offline.UserId, false, offline.LastOnline, ct))
            return;

        try
        {
            await presenceStore.CompleteOfflineAsync(offline);
        }
        catch (PresenceUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not complete the offline check of user {UserId}", offline.UserId);
        }

        // A reconnect that landed after the offline check announced "online" before this "offline".
        if (await IsOnlineAsync(offline.UserId))
            await AnnounceAsync(offline.UserId, true, null, ct);
    }

    private async Task ReportLostAsync(PresenceConnection connection, CancellationToken ct)
    {
        foreach (var listener in lossListeners)
        {
            try
            {
                await listener.ConnectionLostAsync(connection, ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception, "Could not report the lost connection {ConnectionId} of user {UserId}",
                    connection.ConnectionId, connection.UserId);
            }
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

    private async Task<bool> AnnounceAsync(
        string userId, bool isOnline, DateTimeOffset? lastOnline, CancellationToken ct)
    {
        try
        {
            await announcer.AnnounceAsync(userId, isOnline, lastOnline, ct);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception, "Could not tell peers user {UserId} is online: {IsOnline}", userId, isOnline);
            return false;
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
