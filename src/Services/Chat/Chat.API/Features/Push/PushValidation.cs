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

    public static IRuleBuilderOptions<T, string?> MustBeBase64UrlKey<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(key => key is { Length: > 0 and <= MaxKeyLength } && Base64UrlRegex().IsMatch(key))
            .WithMessage("{PropertyName} must be base64url.");

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex Base64UrlRegex();
}
