using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.FindUser;

public class Endpoint(IDocumentStore store, FindProfileByEmail findProfileByEmail) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/chat/users");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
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
