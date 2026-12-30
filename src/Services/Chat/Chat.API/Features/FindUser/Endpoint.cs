using Chat.Api.Authentication;
using Chat.Api.RateLimiting;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.FindUser;

public class Endpoint(IDocumentStore store, FindProfileByEmail findProfileByEmail, IRateLimiter rateLimiter)
    : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/chat/users");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var decision = await rateLimiter.TakeAsync(User.UserId(), RateLimitedAction.Lookup);
        if (!decision.IsAllowed)
        {
            await HttpContext.SendTooManyRequestsAsync(decision.RetryAfter, ct);
            return;
        }

        await using var session = store.QuerySession();
        var profile = await findProfileByEmail(session, new FindProfileByEmailParameters(req.Email!), ct);
        if (profile is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(new Response(profile.Id, ProfileNames.DisplayName(profile), profile.Username), ct);
    }
}
