using Chat.Storage.Documents;

namespace Chat.Api.Features;

public static class ProfileNames
{
    // GetProfiles leaves out deleted profiles, so a missing profile is a deleted user.
    public const string DeletedUser = "Deleted user";

    public static string DisplayName(ProfileDocument profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.DisplayName))
            return profile.DisplayName;

        var fullName = string.Join(' ', new[] { profile.Firstname, profile.Lastname }
            .Where(name => !string.IsNullOrWhiteSpace(name)));
        return fullName.Length > 0 ? fullName : profile.Username;
    }
}
