using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Library;

namespace SoundNation.Core.Settings;

/// <summary>
/// How sounds are played and kept in memory, stored in the settings file under <c>sounds</c>.
/// </summary>
/// <remarks>
/// A value that is not set is <see langword="null"/>, so that a missing key means the default and never
/// a zero or an off the user did not choose. Read the <c>Effective</c> properties; set the others.
/// </remarks>
public sealed record SoundSettings
{
    /// <summary>The memory for decoded sounds, in MB, unless another amount is chosen.</summary>
    public const int DefaultMemoryBudgetMb = 1024;

    /// <summary>The least memory for decoded sounds, in MB.</summary>
    public const int MinMemoryBudgetMb = 128;

    /// <summary>The most memory for decoded sounds, in MB.</summary>
    public const int MaxMemoryBudgetMb = 16384;

    /// <summary>Gets whether to even out the loudness of sounds that do not say otherwise themselves.</summary>
    public bool? Normalize { get; init; }

    /// <summary>Gets the loudness to aim for, in LUFS.</summary>
    public double? TargetLufs
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the memory for decoded sounds, in MB.</summary>
    public int? MemoryBudgetMb { get; init; }

    /// <summary>
    /// Gets a value indicating whether starting a sound stops every other one, also one that overlaps itself.
    /// </summary>
    public bool OneAtATime { get; init; }

    /// <summary>Gets a value indicating whether to even out loudness. On unless turned off.</summary>
    [JsonIgnore]
    public bool EffectiveNormalize => Normalize ?? true;

    /// <summary>Gets the loudness to aim for, in the range <see cref="PlaybackGain"/> accepts.</summary>
    [JsonIgnore]
    public double EffectiveTargetLufs =>
        Math.Clamp(TargetLufs ?? PlaybackGain.DefaultTargetLufs, PlaybackGain.MinTargetLufs, PlaybackGain.MaxTargetLufs);

    /// <summary>Gets the memory for decoded sounds, in bytes.</summary>
    [JsonIgnore]
    public long EffectiveMemoryBudgetBytes =>
        (long)Math.Clamp(MemoryBudgetMb ?? DefaultMemoryBudgetMb, MinMemoryBudgetMb, MaxMemoryBudgetMb) << 20;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
