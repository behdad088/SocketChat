using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Chat.Api.Calls;

public sealed record IceServer(string[] Urls, string? Username, string? Credential);

public sealed record IceServers(IceServer[] Servers, DateTimeOffset ExpiresAt);

// TURN REST credentials: username "<unix expiry seconds>:<user id>", password base64(HMAC-SHA1(secret, username)).
// coturn checks both with use-auth-secret and refuses the username once its expiry has passed.
public sealed class TurnCredentials(IOptions<TurnOptions> options, TimeProvider timeProvider)
{
    public IceServers? Issue(string userId)
    {
        var turn = options.Value;
        if (!turn.IsConfigured)
            return null;

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            (timeProvider.GetUtcNow() + turn.CredentialTtl).ToUnixTimeSeconds());
        var username = $"{expiresAt.ToUnixTimeSeconds()}:{userId}";
        var credential = Convert.ToBase64String(
            HMACSHA1.HashData(Encoding.UTF8.GetBytes(turn.Secret!), Encoding.UTF8.GetBytes(username)));

        IceServer[] servers = turn.StunUrls.Length > 0
            ? [new IceServer(turn.StunUrls, null, null), new IceServer(turn.TurnUrls, username, credential)]
            : [new IceServer(turn.TurnUrls, username, credential)];
        return new IceServers(servers, expiresAt);
    }
}
