namespace Identity.API.RateLimiting;

public sealed class IdentityRateLimitOptions
{
    public const string SectionName = "RateLimits";

    public int TokenPerMinute { get; set; } = 20;

    public int LoginNamePerMinute { get; set; } = 5;
}
