using System.ComponentModel.DataAnnotations;

namespace Chat.Api.Authentication;

public sealed record AuthenticationConfigurations
{
    [ConfigurationKeyName("Authentication:Authority")]
    [Required]
    public required string Authority { get; init; }

    [ConfigurationKeyName("Authentication:Audience")]
    [Required]
    public required string Audience { get; init; }

    [ConfigurationKeyName("Authentication:MetadataAddress")]
    public string? MetadataAddress { get; init; }
}
