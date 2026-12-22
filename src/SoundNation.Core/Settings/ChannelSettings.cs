using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// One engine channel's fader, mute and sends. Levels are linear: 1 is unity and 0 is silent.
/// </summary>
/// <remarks>
/// Zero and off are choices, so a value that is not set is <see langword="null"/> and means the
/// channel's default. <see cref="AudioSettings.MicrophoneMix"/> and <see cref="AudioSettings.SoundsMix"/>
/// give the values to use.
/// </remarks>
public sealed record ChannelSettings
{
    /// <summary>The highest level the audio engine accepts.</summary>
    public const double MaxLevel = 16;

    /// <summary>Gets the channel's level.</summary>
    public double? Level
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets whether the channel is muted.</summary>
    public bool? Muted { get; init; }

    /// <summary>Gets how much of the channel the user hears.</summary>
    public double? Me
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets how much of the channel others hear.</summary>
    public double? Others
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    // A level out of range is a mistake, not a wish for the loudest or most silent one.
    internal ChannelMix Resolve(ChannelMix defaults) => new(
        Accepted(Level) ?? defaults.Level,
        Muted ?? defaults.Muted,
        Accepted(Me) ?? defaults.Me,
        Accepted(Others) ?? defaults.Others);

    private static float? Accepted(double? level) => level is >= 0 and <= MaxLevel ? (float)level : null;
}
