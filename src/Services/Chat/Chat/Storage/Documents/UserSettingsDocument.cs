namespace Chat.Storage.Documents;

public sealed record UserSettingsDocument
{
    public required string Id { get; init; }
    public bool ReadReceipts { get; init; } = true;
    public int Version { get; init; }
}
