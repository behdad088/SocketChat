using Chat.Api.Authentication;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.GetSettings;

public class Endpoint(IDocumentStore store, GetUserSettings getUserSettings) : EndpointWithoutRequest<SettingsResponse>
{
    public override void Configure()
    {
        Get("/chat/settings");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var caller = User.UserId();
        await using var session = store.QuerySession();
        var settings = await getUserSettings(session, new GetUserSettingsParameters([caller]), ct);
        await Send.OkAsync(new SettingsResponse(ReadReceipts.IsOn(settings.GetValueOrDefault(caller))), ct);
    }
}
