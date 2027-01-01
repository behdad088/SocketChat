using System.Security.Cryptography;
using System.Text;

namespace Chat.Storage.Documents;

public sealed record PushSubscriptionDocument
{
    // Saving one more evicts the user's oldest: an old subscription is usually a browser that is gone.
    public const int MaxPerUser = 10;

    public required string Id { get; init; }
    public required string UserId { get; init; }
    public required string Endpoint { get; init; }
    public required string P256dh { get; init; }
    public required string Auth { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    // A browser profile has one endpoint, so the endpoint identifies the subscription; hashed to keep the id short.
    public static string CreateId(string endpoint) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
}
