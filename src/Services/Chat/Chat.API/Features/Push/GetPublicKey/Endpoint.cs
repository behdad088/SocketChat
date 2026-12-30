using System.Text.Json.Serialization;
using Chat.Api.Push;
using Microsoft.Extensions.Options;

namespace Chat.Api.Features.Push.GetPublicKey;

public record Response([property: JsonPropertyName("public_key")] string PublicKey);

public class Endpoint(IOptions<WebPushOptions> options) : EndpointWithoutRequest<Response>
{
    public override void Configure()
    {
        Get("/chat/push/public-key");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!options.Value.IsConfigured)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(new Response(options.Value.PublicKey!), ct);
    }
}
