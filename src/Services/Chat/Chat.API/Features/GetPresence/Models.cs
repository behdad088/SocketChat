using System.Text.Json.Serialization;

namespace Chat.Api.Features.GetPresence;

public sealed class Request
{
    [BindFrom("user_id")]
    public List<string>? UserIds { get; init; }
}

public record Response([property: JsonPropertyName("users")] IReadOnlyList<UserPresence> Users);

public record UserPresence(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("is_online")] bool IsOnline,
    [property: JsonPropertyName("last_online")] DateTimeOffset? LastOnline);
