using Microsoft.Extensions.Options;

namespace Chat.Api.Calls;

public sealed class CallSweeper(
    ICallStore store,
    CallReferee referee,
    TimeProvider timeProvider,
    IOptions<CallOptions> options,
    ILogger<CallSweeper> logger) : BackgroundService
{
    private const int MaxBatches = 10;

    private CallOptions Options => options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Options.SweepInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await SweepAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(exception, "Call sweep failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var due = await store.TakeDueAsync(Options.SweepBatchSize);
            foreach (var deadline in due)
                await HandleAsync(deadline, ct);
            if (due.Count < Options.SweepBatchSize)
                break;
        }
    }

    private async Task HandleAsync(DueCallDeadline deadline, CancellationToken ct)
    {
        try
        {
            await referee.HandleDueAsync(deadline, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception, "Could not handle the {Kind} deadline of call {CallId}", deadline.Kind, deadline.CallId);
        }
    }
}
