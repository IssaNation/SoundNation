using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// Which part of its file a sound plays, and how it fades in and out. The file itself is never changed. All times
/// are in seconds and count from the start of the file as it was decoded.
/// </summary>
/// <remarks>
/// The file may be shorter than the times say, because it was replaced by another one. Whoever plays the sound
/// limits them to what is there.
/// </remarks>
public sealed record SoundTrim
{
    /// <summary>Gets where the sound starts.</summary>
    public double Start { get; init; }

    /// <summary>Gets where the sound ends, or <see langword="null"/> for the end of the file.</summary>
    public double? End { get; init; }

    /// <summary>Gets how long the sound fades in, from <see cref="Start"/>.</summary>
    public double FadeIn { get; init; }

    /// <summary>Gets how long the sound fades out, up to its end.</summary>
    public double FadeOut { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Limits the times to what is there. If nothing of the part is, for example because the file was replaced by a
    /// shorter one, that is the whole sound. Fades that are longer than the part together are shortened in proportion.
    /// </summary>
    /// <param name="length">The length of the sound in seconds.</param>
    /// <returns>The part that plays, always with an <see cref="End"/>.</returns>
    public SoundTrim FitTo(double length)
    {
        length = RepairTime(length);
        var trim = Repair(this) ?? new();
        var start = trim.Start;
        var end = Math.Min(trim.End ?? length, length);
        if (start >= end)
        {
            (start, end) = (0, length);
        }

        var fades = trim.FadeIn + trim.FadeOut;
        var shorter = fades > end - start ? (end - start) / fades : 1;
        return trim with { Start = start, End = end, FadeIn = trim.FadeIn * shorter, FadeOut = trim.FadeOut * shorter };
    }

    /// <summary>
    /// Brings the times into range.
    /// </summary>
    /// <returns>The trim, or <see langword="null"/> if it changes nothing about the sound.</returns>
    internal static SoundTrim? Repair(SoundTrim? trim)
    {
        if (trim is null)
        {
            return null;
        }

        var start = RepairTime(trim.Start);
        var repaired = trim with
        {
            Start = start,
            End = trim.End is { } end && double.IsFinite(end) && end > start ? end : null,
            FadeIn = RepairTime(trim.FadeIn),
            FadeOut = RepairTime(trim.FadeOut),
        };
        return repaired == new SoundTrim() ? null : repaired;
    }

    private static double RepairTime(double seconds) => double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
}
