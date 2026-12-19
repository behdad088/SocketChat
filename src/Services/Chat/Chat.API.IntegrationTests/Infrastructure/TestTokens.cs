using System.Security.Cryptography;
using Chat.Api.Authentication;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Chat.API.IntegrationTests.Infrastructure;

public static class TestTokens
{
    public const string Issuer = "https://identity.test";
    public const string Audience = "chat";

    public static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    public static string Create(
        string userId,
        string[]? scopes = null,
        string[]? permissions = null,
        string audience = Audience,
        string issuer = Issuer,
        DateTime? expires = null)
    {
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(5);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expiresAt.AddMinutes(-10),
            NotBefore = expiresAt.AddMinutes(-10),
            Expires = expiresAt,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = userId,
                ["scope"] = scopes ?? ["openid", "profile", ChatPermissions.Scope],
                [ChatPermissions.ClaimType] = permissions ?? [ChatPermissions.Read, ChatPermissions.Write]
            },
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256)
        });
    }
}
