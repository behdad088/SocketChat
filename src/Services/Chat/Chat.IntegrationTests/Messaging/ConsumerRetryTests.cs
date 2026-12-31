using Chat.Messaging;
using FluentValidation;
using MassTransit;
using MassTransit.Testing;
using System.Net.Sockets;
using Npgsql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Chat.IntegrationTests.Messaging;

public class ConsumerRetryTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(10);

    [Fact]
    public void DefaultScheduleStartsFastAndLastsAbout14Minutes()
    {
        var options = new ConsumerRetryOptions();

        options.Schedule.Take(5).ShouldBe(
            new[] { 50, 100, 150, 200, 250 }.Select(ms => TimeSpan.FromMilliseconds(ms)));
        options.Schedule.Count.ShouldBe(17);
        options.RetryLimit.ShouldBe(17);
        var total = options.Schedule.Aggregate(TimeSpan.Zero, (sum, interval) => sum + interval);
        total.ShouldBeInRange(TimeSpan.FromMinutes(13), TimeSpan.FromMinutes(15));
    }

    [Fact]
    public void ConfiguredScheduleReplacesTheDefault()
    {
        var provider = Services(new Dictionary<string, string?> { ["ConsumerRetry:Intervals:0"] = "00:00:01" })
            .BuildServiceProvider();

        provider.GetRequiredService<IOptions<ConsumerRetryOptions>>().Value.Schedule
            .ShouldBe([TimeSpan.FromSeconds(1)]);
    }

    public static TheoryData<string[]> UnusableSchedules => new()
    {
        new[] { "-00:00:01" },
        Enumerable.Repeat("00:02:00", 11).ToArray()
    };

    [Theory]
    [MemberData(nameof(UnusableSchedules))]
    public void StartupValidationRejectsUnusableSchedules(string[] intervals)
    {
        var settings = intervals
            .Select((interval, index) => (Key: $"ConsumerRetry:Intervals:{index}", Value: (string?)interval))
            .ToDictionary(setting => setting.Key, setting => setting.Value);
        var validator = Services(settings).BuildServiceProvider().GetRequiredService<IStartupValidator>();

        Should.Throw<OptionsValidationException>(() => validator.Validate());
    }

    public static IEnumerable<object[]> Outages => OutageExceptions.Keys.Select(name => new object[] { name });

    private static readonly Dictionary<string, Func<Exception>> OutageExceptions = new()
    {
        ["timeout"] = () => new TimeoutException("test"),
        ["transient npgsql"] = () => new NpgsqlException("test", new SocketException()),
        ["wrapped timeout"] = () => new InvalidOperationException("test", new TimeoutException("test")),
        ["broker connection"] = () => new ConnectionException("test")
    };

    public static IEnumerable<object[]> UnexpectedErrors => UnexpectedExceptions.Keys.Select(name => new object[] { name });

    private static readonly Dictionary<string, Func<Exception>> UnexpectedExceptions = new()
    {
        ["invalid operation"] = () => new InvalidOperationException("test"),
        ["postgres rejects the data"] = () => new PostgresException("test", "ERROR", "ERROR", "22P05")
    };

    [Theory]
    [MemberData(nameof(Outages))]
    public async Task RetriesAnOutageOncePerInterval(string outage)
    {
        var attempts = await FailAsync(OutageExceptions[outage], intervals: 10);

        attempts.ShouldBe(11);
    }

    [Theory]
    [MemberData(nameof(UnexpectedErrors))]
    public async Task StopsAnUnexpectedErrorAfterEightRetries(string error)
    {
        var attempts = await FailAsync(UnexpectedExceptions[error], intervals: 10);

        attempts.ShouldBe(9);
    }

    [Fact]
    public async Task DoesNotRetryAValidationException()
    {
        var attempts = await FailAsync(() => new ValidationException("test"), intervals: 3);

        attempts.ShouldBe(1);
    }

    private static IServiceCollection Services(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddConsumerRetry(configuration);
    }

    private static async Task<int> FailAsync(Func<Exception> exception, int intervals)
    {
        var failure = new Failure(exception);
        var settings = Enumerable.Range(0, intervals)
            .ToDictionary(index => $"ConsumerRetry:Intervals:{index}", _ => (string?)Short.ToString());
        await using var provider = Services(settings)
            .AddSingleton(failure)
            .AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<FailingConsumer>();
                x.UsingInMemory((context, cfg) => cfg.ReceiveEndpoint("consumer-retry-test", endpoint =>
                {
                    endpoint.UseConsumerRetry(context);
                    endpoint.ConfigureConsumer<FailingConsumer>(context);
                }));
            })
            .BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        await harness.Bus.Publish(new FailingProbe());

        (await harness.Published.Any<Fault<FailingProbe>>()).ShouldBeTrue();
        return failure.Attempts;
    }

    public sealed record FailingProbe;

    public sealed class Failure(Func<Exception> exception)
    {
        private int _attempts;

        public int Attempts => _attempts;

        public Exception Next()
        {
            Interlocked.Increment(ref _attempts);
            return exception();
        }
    }

    public sealed class FailingConsumer(Failure failure) : IConsumer<FailingProbe>
    {
        public Task Consume(ConsumeContext<FailingProbe> context) => throw failure.Next();
    }
}
