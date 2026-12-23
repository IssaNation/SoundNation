namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The coefficients of a <see cref="Biquad"/>, after Robert Bristow-Johnson's "Audio EQ Cookbook". A gain of 0 dB does nothing at all.
/// </summary>
internal readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    /// <summary>Gets the filter that gives back what it gets.</summary>
    public static BiquadCoefficients Identity { get; } = new(1, 0, 0, 0, 0);

    /// <summary>Compares each number. What the compiler would make of it allocates at its first use, which is on the capture thread.</summary>
    public bool Equals(BiquadCoefficients other) => B0 == other.B0 && B1 == other.B1 && B2 == other.B2 && A1 == other.A1 && A2 == other.A2;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(B0, B1, B2, A1, A2);

    /// <summary>Takes out what is below a frequency, by 12 dB per octave (Butterworth).</summary>
    public static BiquadCoefficients LowCut(double frequency)
    {
        var (sin, cos) = Angle(frequency);
        var alpha = sin / Math.Sqrt(2);
        return Normalize((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Turns up or down what is around a frequency.</summary>
    public static BiquadCoefficients Bell(double frequency, double q, double decibels)
    {
        var (sin, cos) = Angle(frequency);
        var a = Math.Pow(10, decibels / 40);
        var alpha = sin / (2 * q);
        return Normalize(1 + (alpha * a), -2 * cos, 1 - (alpha * a), 1 + (alpha / a), -2 * cos, 1 - (alpha / a));
    }

    /// <summary>Turns up or down what is below a frequency, with a slope of 1. At the frequency it is half the decibels.</summary>
    public static BiquadCoefficients LowShelf(double frequency, double decibels) => Shelf(frequency, decibels, side: 1);

    /// <summary>Turns up or down what is above a frequency, with a slope of 1. At the frequency it is half the decibels.</summary>
    public static BiquadCoefficients HighShelf(double frequency, double decibels) => Shelf(frequency, decibels, side: -1);

    // The two shelves are the same but for the sign of the cosine and of the middle coefficients.
    private static BiquadCoefficients Shelf(double frequency, double decibels, int side)
    {
        var (sin, cos) = Angle(frequency);
        cos *= side;
        var a = Math.Pow(10, decibels / 40);
        var edge = Math.Sqrt(2 * a) * sin;
        return Normalize(
            a * (a + 1 - ((a - 1) * cos) + edge),
            side * 2 * a * (a - 1 - ((a + 1) * cos)),
            a * (a + 1 - ((a - 1) * cos) - edge),
            a + 1 + ((a - 1) * cos) + edge,
            side * -2 * (a - 1 + ((a + 1) * cos)),
            a + 1 + ((a - 1) * cos) - edge);
    }

    private static (double Sin, double Cos) Angle(double frequency) => Math.SinCos(2 * Math.PI * frequency / AudioEngineFormat.SampleRate);

    private static BiquadCoefficients Normalize(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
}
