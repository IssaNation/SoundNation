namespace SoundNation.Audio.Tests.Loudness;

/// <summary>
/// Test signals of EBU Tech 3341, 48 kHz stereo with the same signal in both channels.
/// </summary>
internal static class LoudnessSignals
{
    private const int Rate = TestAudio.Rate;

    public static float[] Silence(double seconds) => new float[(int)Math.Round(seconds * Rate) * 2];

    public static float[] Sine(double frequency, double dbfs, double seconds)
    {
        var amplitude = Math.Pow(10, dbfs / 20);
        return Stereo((int)Math.Round(seconds * Rate), i => amplitude * Math.Sin(2 * Math.PI * frequency * i / Rate));
    }

    /// <summary>One second of a sine with 10 ms fades. The amplitude is linear.</summary>
    public static float[] TaperedSine(double frequency, double amplitude, double phaseDegrees) => Stereo(
        Rate,
        i => Fade(i, Rate, Rate / 100) * amplitude * Math.Sin((2 * Math.PI * frequency * i / Rate) + (phaseDegrees * Math.PI / 180)));

    /// <summary>
    /// Cases 20 to 23: made at 192 kHz, an 8 kHz sine of 0.5 that holds one period of a 12 kHz sine of 1,
    /// low-pass filtered, then every fourth sample from the offset on.
    /// </summary>
    public static float[] Burst(int offset)
    {
        const int Oversampling = 4;
        const int LowPeriod = 24;
        const int HighPeriod = 16;
        const int Before = 1000 * LowPeriod;
        const int Total = Before + HighPeriod + Before;
        const int Half = 255;
        const double Cutoff = 21_000.0 / (Rate * Oversampling);

        var signal = new double[Total];
        for (var i = 0; i < Total; i++)
        {
            var value = i is >= Before and < Before + HighPeriod
                ? Math.Sin(2 * Math.PI * (i - Before) / HighPeriod)
                : 0.5 * Math.Sin(2 * Math.PI * (i < Before ? i : i - Before - HighPeriod) / LowPeriod);
            signal[i] = value * Fade(i, Total, Rate * Oversampling / 100);
        }

        // A sinc with a Blackman window.
        var filter = new double[(2 * Half) + 1];
        for (var k = -Half; k <= Half; k++)
        {
            var sinc = k == 0 ? 2 * Cutoff : Math.Sin(2 * Math.PI * Cutoff * k) / (Math.PI * k);
            var window = 0.42 + (0.5 * Math.Cos(Math.PI * k / Half)) + (0.08 * Math.Cos(2 * Math.PI * k / Half));
            filter[k + Half] = sinc * window;
        }

        return Stereo((Total - offset) / Oversampling, frame =>
        {
            var center = (frame * Oversampling) + offset;
            var sum = 0.0;
            for (var k = Math.Max(-Half, center - Total + 1); k <= Math.Min(Half, center); k++)
            {
                sum += filter[k + Half] * signal[center - k];
            }

            return sum;
        });
    }

    public static float[] Noise(double seconds, double amplitude, int seed)
    {
        var random = new Random(seed);
        var samples = Silence(seconds);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(amplitude * ((random.NextDouble() * 2) - 1));
        }

        return samples;
    }

    private static double Fade(int at, int length, int fade) => Math.Min(1, Math.Min(at, length - 1 - at) / (double)fade);

    private static float[] Stereo(int frames, Func<int, double> value)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[2 * i] = samples[(2 * i) + 1] = (float)value(i);
        }

        return samples;
    }
}
