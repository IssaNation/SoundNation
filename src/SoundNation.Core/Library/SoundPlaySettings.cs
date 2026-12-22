using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// How a sound plays when its hotkey or its tile is pressed.
/// </summary>
public sealed record SoundPlaySettings
{
    /// <summary>Gets the settings of a sound that has none of its own.</summary>
    public static SoundPlaySettings Default { get; } = new();

    /// <summary>Gets what pressing it again does.</summary>
    public PlayMode Mode { get; init; }

    /// <summary>Gets a value indicating whether the sound repeats until it is stopped.</summary>
    public bool Loop { get; init; }

    /// <summary>Gets who hears it.</summary>
    public SoundAudience Audience { get; init; }

    /// <summary>Gets a value indicating whether all other sounds stop when it starts.</summary>
    public bool StopOthers { get; init; }

    /// <summary>Gets a value indicating whether the microphone is silent while others hear the sound.</summary>
    public bool MuteMicrophone { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
