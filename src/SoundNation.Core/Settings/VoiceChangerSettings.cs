using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The voice changer, stored in the settings file under <c>audio.changer</c>.
/// </summary>
/// <remarks>
/// While it is <see cref="On"/>, the user's real voice is never heard, also not while the changer is loading, has failed, or has no
/// engine or voice. So whatever takes the engine or the voice away has to say what becomes of <see cref="On"/>.
/// </remarks>
public sealed record VoiceChangerSettings
{
    /// <summary>Gets whether others get the changed voice instead of the real one.</summary>
    public bool? On { get; init; }

    /// <summary>Gets the ID of the voice, as the folder of voices has it.</summary>
    public string? Voice { get; init; }

    /// <summary>Gets the full path of the engine's folder.</summary>
    public string? Engine { get; init; }

    /// <summary>
    /// Gets the full path of the folder in which SoundNation keeps the engine that it fetches, if the user chose another one than usual.
    /// </summary>
    public string? EngineHome { get; init; }

    /// <summary>Gets whether the voice comes sooner, for more work of the graphics card.</summary>
    public bool? ShortDelay { get; init; }

    /// <summary>Gets whether the engine stays loaded while the changer is off, so that it can be turned on at once.</summary>
    public bool? KeepReady { get; init; }

    /// <summary>Gets what the user changed about how voices are used, by the ID of the voice.</summary>
    public ImmutableDictionary<string, VoiceTuningSettings> Tunings
    {
        get;
        init => field = value is null ? ImmutableDictionary<string, VoiceTuningSettings>.Empty : value.RemoveRange(value.Where(tuning => tuning.Value is null).Select(tuning => tuning.Key));
    } = ImmutableDictionary<string, VoiceTuningSettings>.Empty;

    /// <summary>Gets a value indicating whether others get the changed voice instead of the real one.</summary>
    [JsonIgnore]
    public bool IsOn => On ?? false;

    /// <summary>Gets a value indicating whether the voice comes sooner, for more work of the graphics card.</summary>
    [JsonIgnore]
    public bool HasShortDelay => ShortDelay ?? false;

    /// <summary>Gets a value indicating whether the engine stays loaded while the changer is off.</summary>
    [JsonIgnore]
    public bool KeepsReady => KeepReady ?? false;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
