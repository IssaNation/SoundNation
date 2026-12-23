namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// A second-order filter for a mono voice. Real-time rules apply.
/// </summary>
/// <remarks>
/// It computes in double precision: in single precision, a filter as low as 80 Hz adds noise of its own.
/// </remarks>
internal sealed class Biquad
{
    // Far below anything that can be heard, and far above the numbers that the processor is slow with.
    private const double Smallest = 1e-15;
    private const double Largest = 1e6;

    private double _first;
    private double _second;

    /// <summary>Forgets everything that went through.</summary>
    public void Reset() => _first = _second = 0;

    /// <summary>
    /// Filters a block in place. If the coefficients change, the old and the new filter run side by side and the block fades from one to
    /// the other, so that nothing clicks.
    /// </summary>
    /// <param name="samples">The block.</param>
    /// <param name="from">The coefficients of the block before.</param>
    /// <param name="to">The coefficients from now on.</param>
    public void Process(Span<float> samples, in BiquadCoefficients from, in BiquadCoefficients to)
    {
        var first = _first;
        var second = _second;
        if (from == to)
        {
            foreach (ref var sample in samples)
            {
                sample = (float)Step(to, sample, ref first, ref second);
            }
        }
        else
        {
            var oldFirst = first;
            var oldSecond = second;
            for (var i = 0; i < samples.Length; i++)
            {
                var old = Step(from, samples[i], ref oldFirst, ref oldSecond);
                var next = Step(to, samples[i], ref first, ref second);
                samples[i] = (float)(old + ((next - old) * (i + 1) / samples.Length));
            }
        }

        _first = Settle(first);
        _second = Settle(second);
    }

    /// <summary>
    /// Makes nothing of what is left of a sound when it no longer matters, and of what is not a number, which would stay for good.
    /// </summary>
    public static double Settle(double state) => Math.Abs(state) is > Smallest and < Largest ? state : 0;

    private static double Step(in BiquadCoefficients c, double input, ref double first, ref double second)
    {
        var output = (c.B0 * input) + first;
        first = (c.B1 * input) - (c.A1 * output) + second;
        second = (c.B2 * input) - (c.A2 * output);
        return output;
    }
}
