using System.Text.Json.Serialization;

namespace Chat.Api.Features.UpdateSettings;

public sealed class Request
{
    [JsonPropertyName("read_receipts")]
    public bool? ReadReceipts { get; init; }
}
