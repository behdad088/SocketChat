using System.Reflection;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Calls;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Calls;

[Collection(ChatApiCollection.Name)]
public class CallSweeperTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Stop_WhileASweepFails_WaitsForTheHandlersInFlight()
    {
        var services = fixture.Factory.Services;
        var store = StallingCallStore.Wrap(services.GetRequiredService<ICallStore>());
        var proxy = (ICallStore)(object)store;
        var referee = ActivatorUtilities.CreateInstance<CallReferee>(services, proxy);
        var sweeper = ActivatorUtilities.CreateInstance<CallSweeper>(services, proxy, referee);

        await sweeper.StartAsync(CancellationToken.None);
        await store.HandlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await store.FailingSweepStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        store.Stopping = true;
        await sweeper.StopAsync(CancellationToken.None);

        store.HandlerFinished.ShouldBeTrue();
        sweeper.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue();
    }

    public class StallingCallStore : DispatchProxy
    {
        private const string StalledCallId = "stalled-call";
        private ICallStore _inner = null!;
        private int _takes;

        public TaskCompletionSource HandlerStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource FailingSweepStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public volatile bool Stopping;

        public volatile bool HandlerFinished;

        public static StallingCallStore Wrap(ICallStore inner)
        {
            var proxy = Create<ICallStore, StallingCallStore>();
            var store = (StallingCallStore)(object)proxy;
            store._inner = inner;
            return store;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(ICallStore.TakeDueAsync) => TakeDueAsync(),
            nameof(ICallStore.GetAsync) when (string)args![0]! == StalledCallId => StallAsync(),
            nameof(ICallStore.ReleaseClaimAsync) when ((DueCallDeadline)args![0]!).CallId == StalledCallId =>
                FinishAsync(),
            _ => method.Invoke(_inner, args),
        };

        // The first sweep claims the stalled deadline; a later one fails once the stop has begun.
        private async Task<IReadOnlyList<DueCallDeadline>> TakeDueAsync()
        {
            if (Interlocked.Increment(ref _takes) == 1)
                return [new DueCallDeadline(StalledCallId, CallDeadlineKind.Ring, 0)];
            FailingSweepStarted.TrySetResult();
            while (!Stopping)
                await Task.Delay(10);
            await Task.Delay(50);
            throw new CallStateUnavailableException(new InvalidOperationException("Redis is down"));
        }

        private async Task<CallState?> StallAsync()
        {
            HandlerStarted.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(1));
            return null;
        }

        private Task FinishAsync()
        {
            HandlerFinished = true;
            return Task.CompletedTask;
        }
    }
}
