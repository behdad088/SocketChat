using System.Text.Json.Serialization;

namespace Chat.Api.Features;

public sealed record SettingsResponse([property: JsonPropertyName("read_receipts")] bool ReadReceipts);
