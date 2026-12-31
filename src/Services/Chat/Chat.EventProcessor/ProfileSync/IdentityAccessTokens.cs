using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.ProfileSync;

public sealed class IdentityAccessTokens(
    IHttpClientFactory httpClientFactory,
    IOptions<ProfileSyncOptions> options,
    TimeProvider timeProvider)
{
    public const string HttpClientName = "identity-token";

    private static readonly TimeSpan RenewBeforeExpiry = TimeSpan.FromSeconds(60);
    private const string UsersReadScope = "identity.users.read";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _renewAt;

    public async Task<string> GetAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is null || timeProvider.GetUtcNow() >= _renewAt)
                (_token, _renewAt) = await RequestAsync(ct);

            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task InvalidateAsync(string rejectedToken, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_token == rejectedToken)
                _token = null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<(string Token, DateTimeOffset RenewAt)> RequestAsync(CancellationToken ct)
    {
        var settings = options.Value;
        using var http = httpClientFactory.CreateClient(HttpClientName);
        using var response = await http.PostAsync("connect/token", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
                ["scope"] = UsersReadScope
            }), ct);
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                    ?? throw new HttpRequestException("Identity returned an empty token response.");
        return (token.AccessToken, timeProvider.GetUtcNow().AddSeconds(token.ExpiresIn) - RenewBeforeExpiry);
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
