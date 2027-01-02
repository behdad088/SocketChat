namespace Chat.Api.Calls;

public sealed class TurnOptions
{
    public const string SectionName = "Turn";
    public const string DevelopmentSecret = "socketchat-dev-turn-secret";

    // coturn's static-auth-secret: both sides sign the TURN REST username with it.
    public string? Secret { get; set; }

    public string[] StunUrls { get; set => field = WithoutBlanks(value); } = [];

    public string[] TurnUrls { get; set => field = WithoutBlanks(value); } = [];

    public TimeSpan CredentialTtl { get; set; } = TimeSpan.FromHours(12);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Secret) && TurnUrls.Length > 0;

    private static string[] WithoutBlanks(string[]? urls) =>
        urls?.Where(url => !string.IsNullOrWhiteSpace(url)).ToArray() ?? [];
}
