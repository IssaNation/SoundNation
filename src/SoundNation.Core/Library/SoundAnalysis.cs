using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// What was measured when a sound was decoded: its length, loudness and peak. Stored with the sound,
/// so playback gain can be worked out without decoding it again.
/// </summary>
/// <remarks>
/// All measurements describe the converted 48 kHz stereo signal that is played, not the source file.
/// Infinity is never stored, because JSON cannot hold it: silence is a <see langword="null"/> loudness.
/// </remarks>
public sealed record SoundAnalysis
{
    /// <summary>
    /// The version of the decoding and measuring rules. Raise it when their results change; sounds
    /// with another version are measured again the next time they are decoded.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>Gets the version of the rules that produced this analysis. A missing key reads as 0.</summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>Gets the length in frames at 48 kHz.</summary>
    public long FrameCount { get; init; }

    /// <summary>Gets the sample rate of the source file in Hz.</summary>
    public int SourceSampleRate { get; init; }

    /// <summary>Gets the number of channels in the source file.</summary>
    public int SourceChannels { get; init; }

    /// <summary>Gets what the source file contained, for example "MP3" or "Opus". For display only.</summary>
    public string? SourceFormat { get; init; }

    /// <summary>
    /// Gets the integrated loudness in LUFS (ITU-R BS.1770), measured over the audible part, or
    /// <see langword="null"/> when the sound is silent.
    /// </summary>
    public double? IntegratedLufs { get; init; }

    /// <summary>Gets the true peak in dBTP, or <see langword="null"/> when every sample is zero.</summary>
    public double? TruePeakDbtp { get; init; }

    /// <summary>Gets the first audible frame (above -60 dBFS). Equal to <see cref="AudibleEndFrame"/> when there is none.</summary>
    public long AudibleStartFrame { get; init; }

    /// <summary>Gets the frame after the last audible one.</summary>
    public long AudibleEndFrame { get; init; }

    /// <summary>Gets a value indicating whether this build's rules produced the analysis.</summary>
    [JsonIgnore]
    public bool IsCurrent => Version == CurrentVersion;

    /// <summary>Gets the length of the sound.</summary>
    [JsonIgnore]
    public TimeSpan Duration => TimeSpan.FromSeconds(FrameCount / 48_000d);

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
