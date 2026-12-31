using System.Text.Json.Serialization;

namespace Chat.EventProcessor.ProfileSync;

public interface IIdentityUsers
{
    Task<IdentityUserPage> ListAsync(string? after, CancellationToken ct);

    Task<IReadOnlyList<IdentityUserRecord>> QueryAsync(IReadOnlyCollection<string> ids, CancellationToken ct);
}

public sealed record IdentityUserVersion(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] int Version);

public sealed record IdentityUserPage(
    [property: JsonPropertyName("users")] IReadOnlyList<IdentityUserVersion> Users,
    [property: JsonPropertyName("next")] string? Next);

public sealed record IdentityUserRecord(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("profile_picture")] string? ProfilePicture,
    [property: JsonPropertyName("email_confirmed")] bool EmailConfirmed,
    [property: JsonPropertyName("version")] int Version);
