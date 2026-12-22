using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Library;

/// <summary>
/// What pressing a sound's hotkey or tile does while the sound plays. If it does not play, it starts.
/// </summary>
[JsonConverter(typeof(LenientEnumConverter<PlayMode>))]
public enum PlayMode
{
    /// <summary>Stops the sound.</summary>
    Stop,

    /// <summary>Pauses the sound, and goes on with it at the next press.</summary>
    Pause,

    /// <summary>Starts the sound from its beginning again.</summary>
    Restart,

    /// <summary>Plays the sound once more on top of itself.</summary>
    Overlap,

    /// <summary>The sound plays only while its hotkey is held. A click on its tile starts and stops it.</summary>
    Hold,
}
