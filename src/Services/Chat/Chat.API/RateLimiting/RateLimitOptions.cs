namespace Chat.Api.RateLimiting;

// Each jar holds up to Capacity tokens and gets one back every RefillEvery; an action takes one from each of its jars.
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    public JarOptions SendBurst { get; set; } = new() { Capacity = 10, RefillEvery = TimeSpan.FromSeconds(1) };

    public JarOptions SendHourly { get; set; } = new() { Capacity = 200, RefillEvery = TimeSpan.FromSeconds(18) };

    public JarOptions Edit { get; set; } = new() { Capacity = 30, RefillEvery = TimeSpan.FromSeconds(2) };

    public JarOptions LookupMinute { get; set; } = new() { Capacity = 10, RefillEvery = TimeSpan.FromSeconds(6) };

    public JarOptions LookupDaily { get; set; } = new() { Capacity = 50, RefillEvery = TimeSpan.FromMinutes(28.8) };

    public JarOptions NewChat { get; set; } = new() { Capacity = 20, RefillEvery = TimeSpan.FromMinutes(72) };

    public JarOptions Requests { get; set; } = new() { Capacity = 300, RefillEvery = TimeSpan.FromMilliseconds(200) };

    public JarOptions Typing { get; set; } = new() { Capacity = 10, RefillEvery = TimeSpan.FromSeconds(2) };

    public JarOptions Call { get; set; } = new() { Capacity = 5, RefillEvery = TimeSpan.FromMinutes(1) };

    public JarOptions CallSignal { get; set; } = new() { Capacity = 200, RefillEvery = TimeSpan.FromMilliseconds(100) };

    public IEnumerable<JarOptions> All() =>
        [SendBurst, SendHourly, Edit, LookupMinute, LookupDaily, NewChat, Requests, Typing, Call, CallSignal];
}

public sealed class JarOptions
{
    public int Capacity { get; set; }

    public TimeSpan RefillEvery { get; set; }

    public bool IsValid => Capacity >= 1 && RefillEvery >= TimeSpan.FromMilliseconds(1);
}
