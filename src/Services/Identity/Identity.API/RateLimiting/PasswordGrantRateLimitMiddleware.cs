namespace Identity.API.RateLimiting;

// Duende's token endpoint isn't endpoint-routed, so the per-login-name limit for the password grant runs here.
public sealed class PasswordGrantRateLimitMiddleware(
    RequestDelegate next,
    LoginNameRateLimiter loginNames,
    ILogger<PasswordGrantRateLimitMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsPost(request.Method) && request.Path.Equals(IdentityRateLimits.TokenPath) &&
            request.HasFormContentType)
        {
            // ReadFormAsync keeps the parsed form on the request, where Duende reads it again.
            IFormCollection form;
            try
            {
                form = await request.ReadFormAsync(context.RequestAborted);
            }
            catch (Exception exception) when (exception is InvalidDataException or BadHttpRequestException)
            {
                logger.LogInformation(exception, "Rejected a token request with an unreadable form");
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.Pragma = "no-cache";
                await context.Response.WriteAsJsonAsync(new { error = "invalid_request" }, context.RequestAborted);
                return;
            }

            if (form["grant_type"] == "password" && !loginNames.TryTake(LoginNameScope.SignIn, form["username"]))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }
        }

        await next(context);
    }
}
