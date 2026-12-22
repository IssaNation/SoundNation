namespace SoundNation.Audio.Tests.Import;

/// <summary>Finds a sine of a known frequency in a 48 kHz stereo signal by least squares.</summary>
internal static class SineFit
{
    /// <summary>
    /// The peak level of the sine in dBFS, and its power over that of everything else in dB.
    /// </summary>
    public static (double LevelDb, double SnrDb) Measure(ReadOnlySpan<float> stereo, int channel, double frequency, int startFrame, int frames)
    {
        double sinSin = 0, cosCos = 0, sinCos = 0, sinSample = 0, cosSample = 0, total = 0;
        for (var i = 0; i < frames; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * frequency * i / TestAudio.Rate);
            double sample = stereo[(2 * (startFrame + i)) + channel];
            sinSin += sin * sin;
            cosCos += cos * cos;
            sinCos += sin * cos;
            sinSample += sample * sin;
            cosSample += sample * cos;
            total += sample * sample;
        }

        var determinant = (sinSin * cosCos) - (sinCos * sinCos);
        var a = ((sinSample * cosCos) - (cosSample * sinCos)) / determinant;
        var b = ((cosSample * sinSin) - (sinSample * sinCos)) / determinant;
        var explained = (a * sinSample) + (b * cosSample);
        return (
            10 * Math.Log10((a * a) + (b * b) + 1e-20),
            10 * Math.Log10(explained / Math.Max(total - explained, 1e-20)));
    }
}
