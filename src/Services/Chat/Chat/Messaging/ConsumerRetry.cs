using System.Net.Sockets;
using FluentValidation;
using MassTransit;
using MassTransit.RetryPolicies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Chat.Messaging;

public sealed class ConsumerRetryOptions
{
    public const string SectionName = "ConsumerRetry";

    // RabbitMQ closes a channel that holds a message unacknowledged for 30 minutes (consumer_timeout).
    public static readonly TimeSpan MaxTotal = TimeSpan.FromMinutes(20);

    // The first retries stay fast: write conflicts reload and succeed within milliseconds. The rest wait out a
    // database outage.
    public static readonly IReadOnlyList<TimeSpan> Default =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(150),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2)
    ];

    // Empty unless configured: the configuration binder appends to a list that already holds values.
    public List<TimeSpan> Intervals { get; set; } = [];

    public IReadOnlyList<TimeSpan> Schedule => Intervals.Count > 0 ? Intervals : Default;

    public int RetryLimit => Schedule.Count;

    // With the default schedule an error that isn't an outage holds its message for about nine seconds: long
    // enough for write conflicts, short enough that a message Postgres will never accept doesn't block the queue.
    public int UnexpectedErrorRetryLimit => Math.Min(8, RetryLimit);

    public bool IsLastAttempt(Exception exception, int retryAttempt) =>
        retryAttempt >= RetryLimit || (retryAttempt >= UnexpectedErrorRetryLimit && !IsOutage(exception));

    public static bool IsOutage(Exception exception) => exception switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException or SocketException or ConnectionException or TransportUnavailableException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsOutage),
        _ => exception.InnerException is { } inner && IsOutage(inner)
    };
}

public static class ConsumerRetryExtensions
{
    public static IServiceCollection AddConsumerRetry(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ConsumerRetryOptions>()
            .Bind(configuration.GetSection(ConsumerRetryOptions.SectionName))
            .Validate(o => o.Schedule.All(interval => interval >= TimeSpan.Zero),
                "ConsumerRetry:Intervals can't hold a negative interval.")
            .Validate(o => o.Schedule.Aggregate(TimeSpan.Zero, (sum, interval) => sum + interval) < ConsumerRetryOptions.MaxTotal,
                $"ConsumerRetry:Intervals must add up to less than {ConsumerRetryOptions.MaxTotal.TotalMinutes} minutes.")
            .ValidateOnStart();

        return services;
    }

    // MassTransit's default is twice the processor count. Messages waiting out an outage in retry keep their slot,
    // so a fixed window stops a large host from holding hundreds of them.
    public const int PrefetchCount = 32;

    public static void UseConsumerRetry(this IReceiveEndpointConfigurator endpoint, IRegistrationContext context)
    {
        if (endpoint is IRabbitMqReceiveEndpointConfigurator rabbitMq)
            rabbitMq.PrefetchCount = PrefetchCount;

        var options = context.GetRequiredService<IOptions<ConsumerRetryOptions>>().Value;
        endpoint.UseMessageRetry(retry =>
        {
            retry.Ignore<ValidationException>();
            retry.SetRetryPolicy(filter =>
                new GiveUpEarlyRetryPolicy(new IntervalRetryPolicy(filter, options.Schedule.ToArray()), options));
        });
    }

    // Stops an unexpected error early while it still counts as handled: MassTransit then publishes the fault and
    // writes MT-Fault-RetryCount, which it skips for an exception the policy declines to handle.
    private sealed class GiveUpEarlyRetryPolicy(IRetryPolicy inner, ConsumerRetryOptions options) : IRetryPolicy
    {
        public void Probe(ProbeContext context) => inner.Probe(context);

        public bool IsHandled(Exception exception) => inner.IsHandled(exception);

        public RetryPolicyContext<T> CreatePolicyContext<T>(T context) where T : class, PipeContext =>
            new PolicyContext<T>(inner.CreatePolicyContext(context), options);

        private sealed class PolicyContext<T>(RetryPolicyContext<T> inner, ConsumerRetryOptions options)
            : RetryPolicyContext<T> where T : class, PipeContext
        {
            public T Context => inner.Context;

            public bool CanRetry(Exception exception, out RetryContext<T> retryContext)
            {
                var canRetry = inner.CanRetry(exception, out var next);
                retryContext = new Retry<T>(next, options, 1);
                return canRetry && !options.IsLastAttempt(exception, 0);
            }

            public Task RetryFaulted(Exception exception) => inner.RetryFaulted(exception);

            public void Cancel() => inner.Cancel();

            public void Dispose() => inner.Dispose();
        }

        private sealed class Retry<T>(RetryContext<T> inner, ConsumerRetryOptions options, int retryAttempt)
            : RetryContext<T> where T : class, PipeContext
        {
            public T Context => inner.Context;

            public CancellationToken CancellationToken => inner.CancellationToken;

            public Exception Exception => inner.Exception;

            public int RetryAttempt => inner.RetryAttempt;

            public int RetryCount => inner.RetryCount;

            public TimeSpan? Delay => inner.Delay;

            public Type ContextType => inner.ContextType;

            public bool CanRetry(Exception exception, out RetryContext<T> retryContext)
            {
                var canRetry = inner.CanRetry(exception, out var next);
                retryContext = new Retry<T>(next, options, retryAttempt + 1);
                return canRetry && !options.IsLastAttempt(exception, retryAttempt);
            }

            public Task RetryFaulted(Exception exception) => inner.RetryFaulted(exception);

            public Task PreRetry() => inner.PreRetry();
        }
    }
}
