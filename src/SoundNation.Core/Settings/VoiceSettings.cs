using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Voice;

namespace SoundNation.Core.Settings;

/// <summary>
/// The effects on the user's voice, stored in the settings file under <c>audio.voice</c>.
/// </summary>
/// <remarks>
/// <see cref="Effects"/> is what counts. <see cref="Preset"/> only says which preset the values were taken from; they can have been
/// changed since. Off until the user turns them on: Discord and others clean the voice too, and twice sounds worse than once.
/// </remarks>
public sealed record VoiceSettings
{
    /// <summary>Gets whether the effects are on.</summary>
    public bool? On { get; init; }

    /// <summary>Gets the ID of the preset the values were taken from.</summary>
    public string? Preset { get; init; }

    /// <summary>Gets the values. One that is not set is that of <see cref="VoicePresets.Clear"/>.</summary>
    public VoiceEffectSettings Effects
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the user's own presets, in the order they were made.</summary>
    [JsonConverter(typeof(LenientListConverter<VoicePresetSettings>))]
    public ImmutableArray<VoicePresetSettings> Presets
    {
        get;

        // A file that was edited by hand can have an empty place.
        init => field = value.IsDefault ? [] : value.RemoveAll(preset => preset is null);
    } = [];

    /// <summary>Gets a value indicating whether the effects are on.</summary>
    [JsonIgnore]
    public bool IsOn => On ?? false;

    /// <summary>Gets the values as chosen, whether or not the effects are on.</summary>
    [JsonIgnore]
    public VoiceEffects ChosenEffects => Effects.Resolve(VoicePresets.Clear.Effects);

    /// <summary>Gets the values to run with now: those chosen, or none of them while the effects are off.</summary>
    [JsonIgnore]
    public VoiceEffects ActiveEffects => IsOn ? ChosenEffects : default;

    /// <summary>
    /// Gets every preset there is: those of SoundNation, then the user's own. An own one without an ID or a name, or with an ID
    /// that is taken, is a mistake in the file and left out. A name that is taken, which can also be so in another language, gets a number.
    /// </summary>
    [JsonIgnore]
    public ImmutableArray<VoicePreset> AllPresets
    {
        get
        {
            var all = VoicePresets.All.ToBuilder();
            foreach (var own in Presets)
            {
                if (!string.IsNullOrWhiteSpace(own.Id)
                    && !string.IsNullOrWhiteSpace(own.Name)
                    && own.Id != VoicePresets.NoneId
                    && !all.Any(preset => preset.Id == own.Id))
                {
                    all.Add(new(own.Id, FreeName(own.Name.Trim()), own.Effects.Resolve(VoicePresets.Clear.Effects), IsOwn: true));
                }
            }

            return all.ToImmutable();

            string FreeName(string name)
            {
                var free = name;
                for (var number = 2; all.Any(preset => string.Equals(preset.Name, free, StringComparison.OrdinalIgnoreCase)); number++)
                {
                    free = $"{name} ({number})";
                }

                return free;
            }
        }
    }

    /// <summary>Gets the preset the values were taken from, or <see langword="null"/> if there is none or it was deleted.</summary>
    [JsonIgnore]
    public VoicePreset? ChosenPreset => AllPresets.FirstOrDefault(preset => preset.Id == (Preset ?? VoicePresets.ClearId));

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
