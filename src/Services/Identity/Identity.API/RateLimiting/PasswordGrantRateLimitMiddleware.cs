namespace Identity.API.RateLimiting;

// Duende's token endpoint isn't endpoint-routed, so the per-login-name limit for the password grant runs here.
public sealed class PasswordGrantRateLimitMiddleware(RequestDelegate next, LoginNameRateLimiter loginNames)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsPost(request.Method) && request.Path.Equals(IdentityRateLimits.TokenPath) &&
            request.HasFormContentType)
        {
            // ReadFormAsync keeps the parsed form on the request, where Duende reads it again.
            var form = await request.ReadFormAsync(context.RequestAborted);
            if (form["grant_type"] == "password" && !loginNames.TryTake(LoginNameScope.SignIn, form["username"]))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }
        }

        await next(context);
    }
}
