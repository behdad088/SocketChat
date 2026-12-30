namespace Chat.Api.Push;

public sealed class WebPushOptions
{
    public const string SectionName = "WebPush";

    public string? PublicKey { get; set; }

    public string? PrivateKey { get; set; }

    // A mailto: or https: contact the push services can reach.
    public string? Subject { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(PublicKey) &&
        !string.IsNullOrWhiteSpace(PrivateKey) &&
        !string.IsNullOrWhiteSpace(Subject);
}
