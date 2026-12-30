using System.Text.Json.Serialization;

namespace Chat.Api.Features.Push.SavePushSubscription;

public sealed class Request
{
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }

    [JsonPropertyName("keys")]
    public SubscriptionKeys? Keys { get; init; }
}

public sealed class SubscriptionKeys
{
    [JsonPropertyName("p256dh")]
    public string? P256dh { get; init; }

    [JsonPropertyName("auth")]
    public string? Auth { get; init; }
}
