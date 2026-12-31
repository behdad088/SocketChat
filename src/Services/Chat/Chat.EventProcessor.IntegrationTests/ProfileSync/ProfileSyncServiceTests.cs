using Chat.EventProcessor.ProfileSync;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.IntegrationTests.ProfileSync;

public class ProfileSyncServiceTests
{
    [Fact]
    public async Task KeepsRunningAfterAFailedRound()
    {
        var round = new FlakyRound();
        var options = Options.Create(new ProfileSyncOptions
        {
            FirstDelay = TimeSpan.Zero,
            Interval = TimeSpan.FromMilliseconds(50)
        });
        using var service = new ProfileSyncService(round, options, NullLogger<ProfileSyncService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await round.SecondCall.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        round.Calls.ShouldBeGreaterThanOrEqualTo(2);
    }

    private sealed class FlakyRound : IProfileSyncRound
    {
        private int _calls;

        public int Calls => _calls;

        public TaskCompletionSource SecondCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ProfileSyncResult> RunAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1)
                throw new HttpRequestException("Identity is unavailable.");

            SecondCall.TrySetResult();
            return Task.FromResult(new ProfileSyncResult(0, 0, 0, 0, 0, false));
        }
    }
}
