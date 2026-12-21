namespace SoundNation.Lab;

/// <summary>Garbage collections so far in this process, per generation, and their total pause time.</summary>
internal readonly record struct GcCounts(int Gen0, int Gen1, int Gen2, TimeSpan TotalPause)
{
    public static GcCounts operator -(GcCounts later, GcCounts earlier) => new(
        later.Gen0 - earlier.Gen0,
        later.Gen1 - earlier.Gen1,
        later.Gen2 - earlier.Gen2,
        later.TotalPause - earlier.TotalPause);

    public GcCounts Subtract(GcCounts earlier) => this - earlier;
}
