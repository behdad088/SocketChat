using System.Text.RegularExpressions;
using FluentValidation;

namespace Chat.Api.Features.Push;

public static partial class PushValidation
{
    public const int MaxEndpointLength = 2048;
    public const int MaxKeyLength = 256;

    public static IRuleBuilderOptions<T, string?> MustBePushEndpoint<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(endpoint =>
                endpoint is { Length: <= MaxEndpointLength } &&
                Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
                uri.Scheme == Uri.UriSchemeHttps)
            .WithMessage($"endpoint must be an https URL of at most {MaxEndpointLength} characters.");

    // The push services of Chrome and the other Chromium browsers, Firefox, Edge and Safari. Saving only these
    // keeps the server from posting to hosts a user picked, such as internal services or one that never answers.
    public static readonly IReadOnlyList<string> KnownPushServiceHosts =
        ["fcm.googleapis.com", "push.services.mozilla.com", "notify.windows.com", "push.apple.com"];

    public static IRuleBuilderOptions<T, string?> MustBeKnownPushService<T>(
        this IRuleBuilder<T, string?> rule, Func<IEnumerable<string>> additionalHosts) =>
        rule.Must(endpoint =>
                Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
                uri.IsDefaultPort &&
                uri.HostNameType == UriHostNameType.Dns &&
                KnownPushServiceHosts.Concat(additionalHosts()).Any(host =>
                    uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase)))
            .WithMessage("endpoint must belong to a browser push service.");

    public static IRuleBuilderOptions<T, string?> MustBeBase64UrlKey<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(key => key is { Length: > 0 and <= MaxKeyLength } && Base64UrlRegex().IsMatch(key))
            .WithMessage("{PropertyName} must be base64url.");

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex Base64UrlRegex();
}
