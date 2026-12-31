namespace Chat.Api.RateLimiting;

public static class TooManyRequests
{
    public static Task SendTooManyRequestsAsync(this HttpContext context, TimeSpan retryAfter, CancellationToken ct)
    {
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        return TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too Many Requests",
                detail: "Slow down and try again later.")
            .ExecuteAsync(context);
    }
}
