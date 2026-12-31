using System.Text.Json.Serialization;

namespace Chat.Api.Features.GetMessages;

public sealed class Request
{
    [BindFrom("ConversationId")]
    [RouteParam]
    public string ConversationId { get; init; } = null!;

    [BindFrom("before")]
    public string? Before { get; init; }

    [BindFrom("limit")]
    public int Limit { get; init; } = 50;
}

public record Response(
    [property: JsonPropertyName("messages")] IReadOnlyList<MessageResponse> Messages,
    [property: JsonPropertyName("next_before")] string? NextBefore);
