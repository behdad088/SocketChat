using System.Text.Json.Serialization;
using Chat.Api.Authentication;
using Chat.Api.Calls;

namespace Chat.Api.Features.Calls.GetIceServers;

public record IceServerResponse(
    [property: JsonPropertyName("urls")] string[] Urls,
    [property: JsonPropertyName("username"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Username,
    [property: JsonPropertyName("credential"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Credential);

public record Response(
    [property: JsonPropertyName("ice_servers")] IceServerResponse[] IceServers,
    [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt);

public class Endpoint(TurnCredentials turnCredentials) : EndpointWithoutRequest<Response>
{
    public override void Configure()
    {
        Get("/chat/calls/ice-servers");
        Policies(ChatPolicies.CanRead, ChatPolicies.CanWrite);
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var issued = turnCredentials.Issue(User.UserId());
        if (issued is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var servers = issued.Servers
            .Select(server => new IceServerResponse(server.Urls, server.Username, server.Credential))
            .ToArray();
        await Send.OkAsync(new Response(servers, issued.ExpiresAt), ct);
    }
}
