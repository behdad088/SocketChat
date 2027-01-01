namespace Chat.Api.Calls;

public sealed class TurnOptions
{
    public const string SectionName = "Turn";

    // coturn's static-auth-secret: both sides sign the TURN REST username with it.
    public string? Secret { get; set; }

    public string[] StunUrls { get; set; } = [];

    public string[] TurnUrls { get; set; } = [];

    public TimeSpan CredentialTtl { get; set; } = TimeSpan.FromHours(12);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Secret) && TurnUrls.Length > 0;
}
