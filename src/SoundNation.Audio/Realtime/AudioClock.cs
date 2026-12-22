namespace SoundNation.Audio.Realtime;

/// <summary>
/// The performance counter in 100 ns units: the unit and origin WASAPI stamps capture packets with, so
/// a packet's time can be compared with the time a control-side change was made. Allocates nothing.
/// </summary>
internal static class AudioClock
{
    public const long TicksPerSecond = 10_000_000;

    public static long Now(TimeProvider time)
    {
        var frequency = time.TimestampFrequency;
        var timestamp = time.GetTimestamp();
        return frequency == TicksPerSecond ? timestamp : (long)((Int128)timestamp * TicksPerSecond / frequency);
    }

    public static long FromFrames(long frames) => frames * TicksPerSecond / AudioEngineFormat.SampleRate;

    /// <summary>The number of frames that cover <paramref name="ticks"/>, rounded up.</summary>
    public static long ToFrames(long ticks) =>
        ((ticks * AudioEngineFormat.SampleRate) + TicksPerSecond - 1) / TicksPerSecond;

    public static double ToMilliseconds(long ticks) => ticks / (TicksPerSecond / 1000.0);
}
