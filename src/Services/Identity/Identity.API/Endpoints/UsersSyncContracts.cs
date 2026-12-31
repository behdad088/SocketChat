using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Identity.API.Endpoints;

public sealed record UserVersionResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] int Version);

public sealed record UserVersionPageResponse(
    [property: JsonPropertyName("users")] IReadOnlyList<UserVersionResponse> Users,
    [property: JsonPropertyName("next")] string? Next);

public sealed record QueryUsersRequest(
    [property: Required, MinLength(1), MaxLength(UsersSyncEndpoints.MaxQueryIds)] IReadOnlyList<string> Ids);

public sealed record SyncUserResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("profile_picture")] string? ProfilePicture,
    [property: JsonPropertyName("email_confirmed")] bool EmailConfirmed,
    [property: JsonPropertyName("version")] int Version);
