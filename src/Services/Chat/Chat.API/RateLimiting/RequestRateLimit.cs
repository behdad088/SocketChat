namespace Chat.Api.RateLimiting;

public sealed class RequestRateLimit : IGlobalPreProcessor
{
    public async Task PreProcessAsync(IPreProcessorContext context, CancellationToken ct)
    {
        var userId = context.HttpContext.User.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(userId))
            return;

        var limiter = context.HttpContext.RequestServices.GetRequiredService<IRateLimiter>();
        var decision = await limiter.TakeAsync(userId, RateLimitedAction.Request);
        if (decision.IsAllowed)
            return;

        // FastEndpoints skips the handler once the response is marked started.
        context.HttpContext.MarkResponseStart();
        await context.HttpContext.SendTooManyRequestsAsync(decision.RetryAfter, ct);
    }
}
