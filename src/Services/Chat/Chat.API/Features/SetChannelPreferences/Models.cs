using System.Text.Json.Serialization;

namespace Chat.Api.Features.SetChannelPreferences;

public sealed class Request
{
    [BindFrom("PeerUserId")]
    public string PeerUserId { get; init; } = null!;

    [JsonPropertyName("state")]
    public string? State { get; init; }

    [JsonPropertyName("is_pinned")]
    public bool? IsPinned { get; init; }
}
