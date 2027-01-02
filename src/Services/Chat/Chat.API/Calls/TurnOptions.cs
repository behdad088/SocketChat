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

    public bool IsLocalOnly => TurnUrls.All(url => Host(url) is "localhost" or "127.0.0.1" or "[::1]");

    private static string Host(string url)
    {
        var address = url[(url.IndexOf(':') + 1)..].Split('?')[0];
        var end = address.StartsWith('[') ? address.IndexOf(']') + 1 : address.IndexOf(':');
        return (end > 0 ? address[..end] : address).ToLowerInvariant();
    }

    private static string[] WithoutBlanks(string[]? urls) =>
        urls?.Where(url => !string.IsNullOrWhiteSpace(url)).ToArray() ?? [];
}
