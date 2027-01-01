namespace Chat.Storage.Documents;

// MessageDocument.Kind: null for a text message.
public static class MessageKinds
{
    public const string Call = "call";
}

public static class CallOutcomes
{
    public const string Completed = "completed";
    public const string Missed = "missed";
    public const string Declined = "declined";
    public const string Busy = "busy";
    public const string Failed = "failed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Completed, Missed, Declined, Busy, Failed]);

    public static bool CountsAsUnread(string outcome) => outcome is Missed or Busy;
}

public sealed record CallRecord
{
    public required string CallId { get; init; }
    public required string Outcome { get; init; }
    public int? DurationSeconds { get; init; }
}

public sealed record CallPreview
{
    public required string CallerId { get; init; }
    public required string Outcome { get; init; }
    public int? DurationSeconds { get; init; }
}
