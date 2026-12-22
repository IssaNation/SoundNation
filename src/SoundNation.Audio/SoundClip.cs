namespace SoundNation.Audio;

/// <summary>
/// A fully decoded sound held in memory in the engine format (<see cref="AudioEngineFormat"/>):
/// 48 kHz stereo float, interleaved. Immutable, so any number of voices on any thread can play it.
/// </summary>
/// <remarks>
/// About 1 MB per 2.7 seconds. <see cref="Import.SoundFileDecoder"/> makes clips from sound files.
/// </remarks>
public sealed class SoundClip
{
    private SoundClip(float[] samples)
    {
        Samples = samples;
    }

    /// <summary>
    /// Gets the number of frames (one left and one right sample each).
    /// </summary>
    public int FrameCount => Samples.Length / AudioEngineFormat.ChannelCount;

    /// <summary>
    /// Gets the length of the sound.
    /// </summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)FrameCount / AudioEngineFormat.SampleRate);

    /// <summary>
    /// Gets the samples: left and right, alternating.
    /// </summary>
    public ReadOnlySpan<float> InterleavedStereo => Samples;

    // Interleaved left, right. Read directly by the audio threads; never written after construction.
    internal float[] Samples { get; }

    /// <summary>
    /// Creates a clip from interleaved stereo samples at 48 kHz. The samples are copied.
    /// </summary>
    /// <param name="interleavedStereo">Left and right samples, alternating, nominally between -1 and 1.</param>
    /// <returns>The clip.</returns>
    /// <exception cref="ArgumentException">The sample count is odd, or a sample is not a finite number.</exception>
    public static SoundClip FromInterleavedStereo(ReadOnlySpan<float> interleavedStereo) =>
        FromOwnedSamples(interleavedStereo.ToArray());

    // Takes ownership of the array: the caller must not keep or change it.
    internal static SoundClip FromOwnedSamples(float[] interleavedStereo)
    {
        if (interleavedStereo.Length % AudioEngineFormat.ChannelCount != 0)
        {
            throw new ArgumentException("Stereo samples come in pairs; the count must be even.", nameof(interleavedStereo));
        }

        foreach (var sample in interleavedStereo)
        {
            if (!float.IsFinite(sample))
            {
                throw new ArgumentException("Every sample must be a finite number.", nameof(interleavedStereo));
            }
        }

        return new SoundClip(interleavedStereo);
    }
}
