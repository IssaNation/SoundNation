using System.Numerics;

namespace SoundNation.Audio.Loudness;

/// <summary>
/// Measures integrated loudness and true peak by ITU-R BS.1770-5, for 48 kHz stereo.
/// </summary>
/// <remarks>
/// <para>
/// Only the part between the first and the last sample above -60 dBFS counts for the loudness, so
/// silence around a sound does not make it measure quieter and be turned up too much. A sound shorter
/// than one 400 ms gating block is measured as one block of its own length, but of at least 50 ms, so
/// a single click does not measure as very loud.
/// </para>
/// <para>
/// Checked against the EBU Tech 3341 signals (see the tests). A change to any constant here changes
/// stored results: raise <see cref="Core.Library.SoundAnalysis.CurrentVersion"/> with it.
/// </para>
/// </remarks>
internal static class LoudnessMeter
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    // -60 dBFS.
    private const float AudibleThreshold = 0.001f;

    // 100 ms, the step between gating blocks, which are four steps long.
    private const int StepFrames = AudioEngineFormat.SampleRate / 10;
    private const int BlockSteps = 4;
    private const int BlockFrames = StepFrames * BlockSteps;

    // 50 ms.
    private const int MinFrames = AudioEngineFormat.SampleRate / 20;

    private const double AbsoluteGateLufs = -70;

    // -10 LU as a power ratio.
    private const double RelativeGate = 0.1;

    // The K-weighting filter at 48 kHz: BS.1770-5 Table 1 (head shelf) and Table 2 (high-pass, whose
    // forward coefficients are 1, -2, 1).
    private const double ShelfB0 = 1.53512485958697;
    private const double ShelfB1 = -2.69169618940638;
    private const double ShelfB2 = 1.19839281085285;
    private const double ShelfA1 = -1.69065929318241;
    private const double ShelfA2 = 0.73248077421585;
    private const double HighPassA1 = -1.99004745483398;
    private const double HighPassA2 = 0.99007225036621;

    private const int Taps = 12;
    private const int History = Taps - 1;
    private const int ChunkFrames = 4096;

    // BS.1770-5 Annex 2: the 4-times oversampling filter for true peak, 12 taps per phase.
    private static readonly float[][] Phases =
    [
        [0.0017089843750f, 0.0109863281250f, -0.0196533203125f, 0.0332031250000f, -0.0594482421875f, 0.1373291015625f, 0.9721679687500f, -0.1022949218750f, 0.0476074218750f, -0.0266113281250f, 0.0148925781250f, -0.0083007812500f],
        [-0.0291748046875f, 0.0292968750000f, -0.0517578125000f, 0.0891113281250f, -0.1665039062500f, 0.4650878906250f, 0.7797851562500f, -0.2003173828125f, 0.1015625000000f, -0.0582275390625f, 0.0330810546875f, -0.0189208984375f],
        [-0.0189208984375f, 0.0330810546875f, -0.0582275390625f, 0.1015625000000f, -0.2003173828125f, 0.7797851562500f, 0.4650878906250f, -0.1665039062500f, 0.0891113281250f, -0.0517578125000f, 0.0292968750000f, -0.0291748046875f],
        [-0.0083007812500f, 0.0148925781250f, -0.0266113281250f, 0.0476074218750f, -0.1022949218750f, 0.9721679687500f, 0.1373291015625f, -0.0594482421875f, 0.0332031250000f, -0.0196533203125f, 0.0109863281250f, 0.0017089843750f],
    ];

    /// <summary>
    /// Measures a whole sound.
    /// </summary>
    /// <param name="interleavedStereo">The samples, 48 kHz interleaved stereo.</param>
    /// <param name="cancellationToken">Stops the measurement.</param>
    /// <returns>The measurements.</returns>
    public static LoudnessMeasurement Measure(ReadOnlySpan<float> interleavedStereo, CancellationToken cancellationToken = default)
    {
        var (start, end) = FindAudible(interleavedStereo);
        var audible = interleavedStereo[(start * Channels)..(end * Channels)];
        var peak = TruePeak(interleavedStereo, cancellationToken);
        return new LoudnessMeasurement(
            audible.IsEmpty ? null : Integrate(audible, cancellationToken),
            peak > 0 ? 20 * Math.Log10(peak) : null,
            start,
            end);
    }

    // The highest interpolated value for the samples in channel[History..]; those before are history.
    internal static float InterpolatedPeak(ReadOnlySpan<float> channel)
    {
        var frames = channel.Length - History;
        var width = Vector<float>.Count;
        var peaks = Vector<float>.Zero;
        var frame = 0;
        for (; frame + width <= frames; frame += width)
        {
            foreach (var phase in Phases)
            {
                var sum = Vector<float>.Zero;
                for (var tap = 0; tap < Taps; tap++)
                {
                    sum += new Vector<float>(phase[tap]) * new Vector<float>(channel[(History + frame - tap)..]);
                }

                peaks = Vector.Max(peaks, Vector.Abs(sum));
            }
        }

        var peak = InterpolatedPeakScalar(channel[frame..]);
        for (var i = 0; i < width; i++)
        {
            peak = Math.Max(peak, peaks[i]);
        }

        return peak;
    }

    // The same, one sample at a time.
    internal static float InterpolatedPeakScalar(ReadOnlySpan<float> channel)
    {
        var peak = 0f;
        for (var newest = History; newest < channel.Length; newest++)
        {
            foreach (var phase in Phases)
            {
                var sum = 0f;
                for (var tap = 0; tap < Taps; tap++)
                {
                    sum += phase[tap] * channel[newest - tap];
                }

                peak = Math.Max(peak, Math.Abs(sum));
            }
        }

        return peak;
    }

    private static (int Start, int End) FindAudible(ReadOnlySpan<float> samples)
    {
        var first = 0;
        while (first < samples.Length && Math.Abs(samples[first]) <= AudibleThreshold)
        {
            first++;
        }

        if (first == samples.Length)
        {
            return (0, 0);
        }

        var last = samples.Length - 1;
        while (Math.Abs(samples[last]) <= AudibleThreshold)
        {
            last--;
        }

        return (first / Channels, (last / Channels) + 1);
    }

    private static double? Integrate(ReadOnlySpan<float> samples, CancellationToken cancellationToken)
    {
        var frames = samples.Length / Channels;
        var steps = new double[(frames + StepFrames - 1) / StepFrames];
        var left = default(KWeighting);
        var right = default(KWeighting);
        for (var step = 0; step < steps.Length; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var energy = 0.0;
            var chunk = samples[(step * StepFrames * Channels)..Math.Min((step + 1) * StepFrames * Channels, samples.Length)];
            for (var i = 0; i + 1 < chunk.Length; i += Channels)
            {
                var weightedLeft = left.Process(chunk[i]);
                var weightedRight = right.Process(chunk[i + 1]);
                energy += (weightedLeft * weightedLeft) + (weightedRight * weightedRight);
            }

            steps[step] = energy;
        }

        var absoluteGate = Math.Pow(10, (AbsoluteGateLufs + 0.691) / 10);
        if (frames < BlockFrames)
        {
            var power = steps.Sum() / Math.Max(frames, MinFrames);
            return power > absoluteGate ? ToLufs(power) : null;
        }

        // An incomplete step at the end is left out, as BS.1770 asks.
        var blocks = new double[(frames / StepFrames) - BlockSteps + 1];
        for (var block = 0; block < blocks.Length; block++)
        {
            blocks[block] = (steps[block] + steps[block + 1] + steps[block + 2] + steps[block + 3]) / BlockFrames;
        }

        return MeanAbove(blocks, absoluteGate) is { } ungated
            && MeanAbove(blocks, Math.Max(absoluteGate, ungated * RelativeGate)) is { } gated
            ? ToLufs(gated)
            : null;
    }

    private static double? MeanAbove(double[] blocks, double gate)
    {
        var sum = 0.0;
        var count = 0;
        foreach (var block in blocks)
        {
            if (block > gate)
            {
                sum += block;
                count++;
            }
        }

        return count == 0 ? null : sum / count;
    }

    private static double ToLufs(double power) => -0.691 + (10 * Math.Log10(power));

    private static float TruePeak(ReadOnlySpan<float> samples, CancellationToken cancellationToken)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        // Per channel: the last 11 frames of the chunk before, then the chunk.
        var left = new float[History + ChunkFrames];
        var right = new float[History + ChunkFrames];

        // 11 frames of silence at the end bring out the last peaks between samples.
        var total = (samples.Length / Channels) + History;
        for (var start = 0; start < total; start += ChunkFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(ChunkFrames, total - start);
            for (var i = 0; i < count; i++)
            {
                var at = (start + i) * Channels;
                (left[History + i], right[History + i]) = at < samples.Length ? (samples[at], samples[at + 1]) : (0f, 0f);
            }

            peak = Math.Max(peak, InterpolatedPeak(left.AsSpan(0, History + count)));
            peak = Math.Max(peak, InterpolatedPeak(right.AsSpan(0, History + count)));
            left.AsSpan(count, History).CopyTo(left);
            right.AsSpan(count, History).CopyTo(right);
        }

        return peak;
    }

    // Both filter stages for one channel, in transposed direct form II.
    private struct KWeighting
    {
        private double _shelf1;
        private double _shelf2;
        private double _highPass1;
        private double _highPass2;

        public double Process(double input)
        {
            var shelf = (ShelfB0 * input) + _shelf1;
            _shelf1 = (ShelfB1 * input) - (ShelfA1 * shelf) + _shelf2;
            _shelf2 = (ShelfB2 * input) - (ShelfA2 * shelf);

            var output = shelf + _highPass1;
            _highPass1 = (-2 * shelf) - (HighPassA1 * output) + _highPass2;
            _highPass2 = shelf - (HighPassA2 * output);
            return output;
        }
    }
}
