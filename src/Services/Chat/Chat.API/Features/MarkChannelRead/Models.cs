using System.Text.Json.Serialization;

namespace Chat.Api.Features.MarkChannelRead;

public sealed class Request
{
    [BindFrom("PeerUserId")]
    [RouteParam]
    public string PeerUserId { get; init; } = null!;

    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }
}
