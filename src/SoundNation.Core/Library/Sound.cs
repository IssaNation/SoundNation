using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Library;

/// <summary>
/// A sound in the library. Instances are immutable snapshots; <see cref="SoundLibrary"/> changes them.
/// </summary>
public sealed record Sound
{
    /// <summary>Gets the ID.</summary>
    public SoundId Id { get; init; }

    /// <summary>Gets the name shown to the user.</summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// Gets the sound's file, or <see langword="null"/> when the library file named none that can exist.
    /// The sound then counts as missing until it is given a file again.
    /// </summary>
    public SoundMedia? Media { get; init; }

    /// <summary>Gets what was measured when the sound was decoded, or <see langword="null"/> if it has to be measured.</summary>
    public SoundAnalysis? Analysis { get; init; }

    /// <summary>
    /// Gets the sound's own volume in dB, from <see cref="PlaybackGain.MinVolumeDb"/> (silent) to
    /// <see cref="PlaybackGain.MaxVolumeDb"/>. 0, the default, plays it as it is.
    /// </summary>
    public double VolumeDb { get; init; }

    /// <summary>Gets whether to even out this sound's loudness, or <see langword="null"/> to follow the settings.</summary>
    public bool? Normalize { get; init; }

    /// <summary>Gets whether the sound is one of the user's favorites. <see langword="null"/> means no.</summary>
    public bool? IsFavorite { get; init; }

    /// <summary>
    /// Gets the name of the sound's colour in <see cref="SoundPalette"/>, or <see langword="null"/> for an
    /// automatic one. Use <see cref="SoundPalette.ColorOf"/> to show it: a newer build may know more names.
    /// </summary>
    public string? Color { get; init; }

    /// <summary>
    /// Gets the emoji shown for the sound, at most one character as people count them, or
    /// <see langword="null"/>. A picture goes before it; without both, the name's first letter is shown.
    /// </summary>
    public string? Emoji { get; init; }

    /// <summary>Gets the picture shown for the sound, or <see langword="null"/>.</summary>
    public SoundImage? Image { get; init; }

    /// <summary>
    /// Gets how the sound plays, or <see langword="null"/> if that was never changed. Use
    /// <see cref="EffectivePlay"/> to play it.
    /// </summary>
    public SoundPlaySettings? Play { get; init; }

    /// <summary>Gets how the sound plays.</summary>
    [JsonIgnore]
    public SoundPlaySettings EffectivePlay => Play ?? SoundPlaySettings.Default;

    /// <summary>Gets which part of the file plays, or <see langword="null"/> for all of it without fades.</summary>
    public SoundTrim? Trim { get; init; }

    /// <summary>Gets the sound's hotkey, or <see langword="null"/> if it has none.</summary>
    public HotkeySetting? Hotkey { get; init; }

    /// <summary>Gets when the sound was added.</summary>
    public DateTimeOffset? AddedUtc { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
