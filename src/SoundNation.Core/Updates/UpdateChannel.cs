using System.Text.Json.Serialization;

namespace SoundNation.Core.Updates;

/// <summary>
/// Which releases SoundNation updates to. Stored by name in the settings file.
/// </summary>
[JsonConverter(typeof(Settings.LenientEnumConverter<UpdateChannel>))]
public enum UpdateChannel
{
    /// <summary>
    /// Stable releases only.
    /// </summary>
    Stable,

    /// <summary>
    /// Stable releases and pre-releases (versions with a suffix such as <c>-beta.1</c>), whichever is newer.
    /// </summary>
    Beta,
}
