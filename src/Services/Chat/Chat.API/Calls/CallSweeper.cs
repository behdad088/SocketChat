using System.Collections.Concurrent;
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

    private readonly ConcurrentDictionary<(string CallId, CallDeadlineKind Kind), Task> _inFlight = new();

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
        finally
        {
            await Task.WhenAll(_inFlight.Values);
        }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var free = Math.Min(Options.SweepBatchSize, Options.SweepMaxInFlight - _inFlight.Count);
            if (free <= 0)
                break;

            var due = await store.TakeDueAsync(free);
            foreach (var deadline in due)
                Start(deadline, ct);
            if (due.Count < free)
                break;
        }
    }

    // A claimed deadline whose handler is still running is left to come due again after its lease.
    private void Start(DueCallDeadline deadline, CancellationToken ct)
    {
        var member = (deadline.CallId, deadline.Kind);
        var started = new TaskCompletionSource();
        var handler = RunAsync(started.Task, member, deadline, ct);
        if (_inFlight.TryAdd(member, handler))
            started.SetResult();
        else
            started.SetCanceled(CancellationToken.None);
    }

    private async Task RunAsync(
        Task started, (string, CallDeadlineKind) member, DueCallDeadline deadline, CancellationToken ct)
    {
        try
        {
            await started;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await referee.HandleDueAsync(deadline, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception, "Could not handle the {Kind} deadline of call {CallId}", deadline.Kind, deadline.CallId);
        }
        finally
        {
            _inFlight.TryRemove(member, out _);
        }
    }
}
