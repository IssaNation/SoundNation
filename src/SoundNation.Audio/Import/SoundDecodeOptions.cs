namespace SoundNation.Audio.Import;

/// <summary>
/// How <see cref="SoundFileDecoder"/> decodes a file.
/// </summary>
public sealed record SoundDecodeOptions
{
    /// <summary>
    /// Gets the longest sound accepted. The default, 20 minutes, takes 461 MB of memory.
    /// </summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Gets the length in frames at 48 kHz, when the sound was decoded before. With it the memory is
    /// allocated once, at the right size. Take it from an earlier <see cref="SoundClip.FrameCount"/>,
    /// never from the file: that much memory is allocated before anything is decoded.
    /// </summary>
    public long? ExpectedFrames { get; init; }

    /// <summary>
    /// Gets a value indicating whether to measure loudness and peak. Turn it off when the library
    /// already holds a current analysis.
    /// </summary>
    public bool Measure { get; init; } = true;

    /// <summary>
    /// Gets where to report progress, from 0 to 1. Called on the decoding thread.
    /// </summary>
    public IProgress<double>? Progress { get; init; }
}
