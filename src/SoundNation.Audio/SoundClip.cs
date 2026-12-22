using System.Numerics;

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
    private SoundClip(SampleBuffer samples)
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
    /// Copies the samples.
    /// </summary>
    /// <returns>Left and right samples, alternating.</returns>
    public float[] ToArray()
    {
        var copy = Samples.Span.ToArray();
        GC.KeepAlive(this);
        return copy;
    }

    /// <summary>
    /// Finds the lowest and highest sample of each of many equal parts, to draw the sound. It reads the whole sound, which
    /// takes tens of milliseconds for a long one, so do not call it on the UI thread or an audio thread.
    /// </summary>
    /// <param name="columns">The number of parts.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>One entry for each part, for both channels together. All are silent if the sound is empty.</returns>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public SamplePeak[] MeasurePeaks(int columns, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columns);

        var peaks = new SamplePeak[columns];
        var samples = Samples.Span;
        long frames = FrameCount;
        for (var column = 0; column < columns && frames > 0; column++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A sound with fewer frames than columns has some of them in several.
            var start = (int)(column * frames / columns);
            var end = Math.Max(start + 1, (int)((column + 1) * frames / columns));
            peaks[column] = PeakOf(samples[(start * AudioEngineFormat.ChannelCount)..(end * AudioEngineFormat.ChannelCount)]);
        }

        GC.KeepAlive(this);
        return peaks;
    }

    // Interleaved left, right. Read directly by the audio threads; never written after construction. Whoever
    // reads it keeps this clip alive meanwhile, see SampleBuffer. That is why it is not public.
    internal SampleBuffer Samples { get; }

    /// <summary>
    /// Creates a clip from interleaved stereo samples at 48 kHz. The samples are copied.
    /// </summary>
    /// <param name="interleavedStereo">Left and right samples, alternating, nominally between -1 and 1.</param>
    /// <returns>The clip.</returns>
    /// <exception cref="ArgumentException">The sample count is odd, or a sample is not a finite number.</exception>
    public static SoundClip FromInterleavedStereo(ReadOnlySpan<float> interleavedStereo)
    {
        var samples = new SampleBuffer(interleavedStereo.Length);
        samples.Append(interleavedStereo);
        return FromOwnedSamples(samples);
    }

    // Takes ownership of the buffer: the caller must not change it.
    internal static SoundClip FromOwnedSamples(SampleBuffer interleavedStereo)
    {
        if (interleavedStereo.Length % AudioEngineFormat.ChannelCount != 0)
        {
            throw new ArgumentException("Stereo samples come in pairs; the count must be even.", nameof(interleavedStereo));
        }

        foreach (var sample in interleavedStereo.Span)
        {
            if (!float.IsFinite(sample))
            {
                throw new ArgumentException("Every sample must be a finite number.", nameof(interleavedStereo));
            }
        }

        return new SoundClip(interleavedStereo);
    }

    private static SamplePeak PeakOf(ReadOnlySpan<float> samples)
    {
        var (min, max) = (samples[0], samples[0]);
        var (lowest, highest) = (new Vector<float>(min), new Vector<float>(max));
        for (; samples.Length >= Vector<float>.Count; samples = samples[Vector<float>.Count..])
        {
            var next = new Vector<float>(samples);
            lowest = Vector.Min(lowest, next);
            highest = Vector.Max(highest, next);
        }

        for (var i = 0; i < Vector<float>.Count; i++)
        {
            min = Math.Min(min, lowest[i]);
            max = Math.Max(max, highest[i]);
        }

        foreach (var sample in samples)
        {
            min = Math.Min(min, sample);
            max = Math.Max(max, sample);
        }

        return new(min, max);
    }
}
