using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Identity.API.RateLimiting;

public enum LoginNameScope
{
    SignIn,
    ForgotPassword
}

// Counts tries per login name, whichever address they come from. Names differing only in case or surrounding spaces
// share a window.
public sealed class LoginNameRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public LoginNameRateLimiter(IOptions<IdentityRateLimitOptions> options)
    {
        var permitLimit = options.Value.LoginNamePerMinute;
        _limiter = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => IdentityRateLimits.Window(permitLimit)));
    }

    public bool TryTake(LoginNameScope scope, string? loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
            return true;

        using var lease = _limiter.AttemptAcquire($"{scope}:{loginName.Trim().ToUpperInvariant()}");
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
