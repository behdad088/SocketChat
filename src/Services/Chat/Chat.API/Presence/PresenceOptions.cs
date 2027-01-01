namespace Chat.Api.Presence;

public sealed class PresenceOptions
{
    public const string SectionName = "Presence";

    public TimeSpan ConnectionTtl { get; set; } = TimeSpan.FromSeconds(90);

    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan OfflineGrace { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int SweepBatchSize { get; set; } = 100;

    public TimeSpan OfflineClaimLease { get; set; } = TimeSpan.FromSeconds(30);

    public int SweepMaxBatches { get; set; } = 10;

    public int SweepParallelism { get; set; } = 8;
}
