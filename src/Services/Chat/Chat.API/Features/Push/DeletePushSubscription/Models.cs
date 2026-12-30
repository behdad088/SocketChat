using System.Text.Json.Serialization;

namespace Chat.Api.Features.Push.DeletePushSubscription;

public sealed class Request
{
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }
}
