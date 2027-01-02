namespace Chat.Api.Calls;

public sealed class CallOptions
{
    public const string SectionName = "Calls";

    public TimeSpan RingTimeout { get; set; } = TimeSpan.FromSeconds(45);

    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public TimeSpan RejoinGrace { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan PushDelay { get; set; } = TimeSpan.FromSeconds(3);

    public TimeSpan EntryFirstRetry { get; set; } = TimeSpan.FromSeconds(5);

    // A claimed deadline comes due again after this, so it is also the interval between entry retries.
    public TimeSpan ClaimLease { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan SafetyTtl { get; set; } = TimeSpan.FromHours(6);

    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int SweepBatchSize { get; set; } = 100;

    public int SweepMaxInFlight { get; set; } = 100;
}
