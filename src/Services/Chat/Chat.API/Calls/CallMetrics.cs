using System.Diagnostics.Metrics;
using Shared.OpenTelemetry;

namespace Chat.Api.Calls;

public sealed class CallMetrics(Telemetry telemetry)
{
    private readonly Counter<long> _started = telemetry.Metrics.CreateCounter<long>("chat.calls.started");
    private readonly Counter<long> _ended = telemetry.Metrics.CreateCounter<long>("chat.calls.ended");
    private readonly Counter<long> _connected = telemetry.Metrics.CreateCounter<long>("chat.calls.connected");

    public void Started() => _started.Add(1);

    public void Ended(string outcome) => _ended.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Connected(bool relayed) => _connected.Add(1, new KeyValuePair<string, object?>("relayed", relayed));
}
