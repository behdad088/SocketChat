using System.Text.Json.Serialization;

namespace Chat.Api.Features.FindUser;

public sealed class Request
{
    [BindFrom("email")]
    public string? Email { get; init; }
}

public record Response(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("username")] string Username);
