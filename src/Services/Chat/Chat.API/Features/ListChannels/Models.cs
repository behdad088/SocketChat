using System.Text.Json.Serialization;

namespace Chat.Api.Features.ListChannels;

public sealed class Request
{
    [BindFrom("archived")]
    public bool Archived { get; init; }

    [BindFrom("limit")]
    public int Limit { get; init; } = 20;

    [BindFrom("cursor")]
    public string? Cursor { get; init; }
}

public record Response(
    [property: JsonPropertyName("items")] IReadOnlyList<ChannelItem> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);
