namespace Chat.Api.RateLimiting;

public interface IRateLimiter
{
    Task<RateLimitDecision> TakeAsync(string userId, RateLimitedAction action);
}
