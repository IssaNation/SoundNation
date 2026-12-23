using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// What several pages say about profiles.
/// </summary>
internal static class ProfileTexts
{
    /// <summary>
    /// Gets the name of a profile.
    /// </summary>
    /// <param name="profile">The profile, or <see langword="null"/> for "Everyday".</param>
    public static string NameOf(ProfileSettings? profile) =>
        profile is null ? Texts.Profiles_Everyday
        : string.IsNullOrWhiteSpace(profile.Name) ? Texts.Profiles_NoName
        : profile.Name;

    /// <summary>
    /// Says that what the user changes in a part is only for the profile that is on, or <see langword="null"/> while it is not so.
    /// </summary>
    /// <param name="profiles">The profiles.</param>
    /// <param name="part">The part.</param>
    public static string? DescribeOwn(ProfileControl profiles, ProfilePart part)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return profiles.IsOwn(part) ? Texts.Profiles_OnlyFor.With(NameOf(profiles.Active)) : null;
    }
}
