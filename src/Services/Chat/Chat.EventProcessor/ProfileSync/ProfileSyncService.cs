using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.ProfileSync;

public sealed class ProfileSyncService(
    IProfileSyncRound round,
    IOptions<ProfileSyncOptions> options,
    ILogger<ProfileSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(options.Value.FirstDelay, stoppingToken);
            await RunRoundAsync(stoppingToken);

            using var timer = new PeriodicTimer(options.Value.Interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunRoundAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunRoundAsync(CancellationToken ct)
    {
        try
        {
            await round.RunAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Profile sync round failed; the next round runs on schedule");
        }
    }
}
