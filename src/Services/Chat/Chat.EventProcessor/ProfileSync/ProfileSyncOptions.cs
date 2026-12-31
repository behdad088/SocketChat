using System.ComponentModel.DataAnnotations;

namespace Chat.EventProcessor.ProfileSync;

public sealed class ProfileSyncOptions
{
    public const string SectionName = "ProfileSync";

    [Required]
    public Uri? IdentityBaseAddress { get; set; }

    [Required]
    public string ClientId { get; set; } = "chat-profile-sync";

    [Required]
    public string ClientSecret { get; set; } = string.Empty;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan FirstDelay { get; set; } = TimeSpan.FromSeconds(30);

    [Range(0, 100)]
    public int EraseGuardPercent { get; set; } = 10;

    [Range(0, int.MaxValue)]
    public int EraseGuardMinimum { get; set; } = 10;
}
