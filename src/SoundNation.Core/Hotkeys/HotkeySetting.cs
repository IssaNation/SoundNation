using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A hotkey as it is stored, with a sound in the library file or with an action in the settings file.
/// </summary>
public sealed record HotkeySetting
{
    /// <summary>
    /// Gets the chord as <see cref="Chord.ToString"/> writes it, such as <c>Ctrl+Numpad1</c>. A text this
    /// build cannot read is kept, and counts as no hotkey.
    /// </summary>
    public string? Keys { get; init; }

    /// <summary>
    /// Gets a value indicating whether Windows is asked to keep the chord from other programs. Ignored for a
    /// chord that Windows cannot keep.
    /// </summary>
    public bool Reserved { get; init; }

    /// <summary>Gets the chord, or an empty one if <see cref="Keys"/> names none.</summary>
    [JsonIgnore]
    public Chord Chord => Chord.TryParse(Keys, out var chord) ? chord : default;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Makes the setting for a chord.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <param name="reserved">Whether to keep it from other programs, which no mouse button can be.</param>
    /// <returns>The setting, or <see langword="null"/> for an empty chord.</returns>
    public static HotkeySetting? For(Chord chord, bool reserved = false) =>
        chord.IsEmpty ? null : new() { Keys = chord.ToString(), Reserved = reserved && !chord.IsMouse };
}
