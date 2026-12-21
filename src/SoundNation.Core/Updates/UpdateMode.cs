using System.Text.Json.Serialization;

namespace SoundNation.Core.Updates;

/// <summary>
/// What SoundNation does about updates. Stored by name in the settings file.
/// </summary>
[JsonConverter(typeof(Settings.LenientEnumConverter<UpdateMode>))]
public enum UpdateMode
{
    /// <summary>
    /// No update checks: SoundNation makes no network requests at all.
    /// </summary>
    Off,

    /// <summary>
    /// Check for updates and say when one is available; download only when the user asks.
    /// </summary>
    Notify,

    /// <summary>
    /// Check for updates and download them in the background. A downloaded update is installed
    /// when the user quits, or at the next start; SoundNation never restarts itself.
    /// </summary>
    Automatic,
}
