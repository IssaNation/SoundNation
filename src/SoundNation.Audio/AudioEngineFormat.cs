namespace SoundNation.Audio;

/// <summary>
/// The engine's fixed internal format: 48 kHz, stereo, 32-bit float, interleaved (left, right).
/// Windows converts to and from each device's own format in shared mode.
/// </summary>
public static class AudioEngineFormat
{
    /// <summary>
    /// The sample rate in hertz.
    /// </summary>
    public const int SampleRate = 48000;

    /// <summary>
    /// The number of channels: left and right, interleaved.
    /// </summary>
    public const int ChannelCount = 2;

    /// <summary>
    /// Converts a duration to a whole number of frames at <see cref="SampleRate"/>, rounding to the nearest frame.
    /// </summary>
    /// <param name="duration">The duration.</param>
    /// <returns>The number of frames.</returns>
    public static int ToFrames(TimeSpan duration) => checked((int)Math.Round(duration.TotalSeconds * SampleRate));

    /// <summary>
    /// Converts a number of frames at <see cref="SampleRate"/> to milliseconds.
    /// </summary>
    /// <param name="frames">The number of frames.</param>
    /// <returns>The duration in milliseconds.</returns>
    public static double ToMilliseconds(double frames) => frames * 1000.0 / SampleRate;

    internal static TimeSpan ToDuration(int frames) => TimeSpan.FromTicks(frames * TimeSpan.TicksPerSecond / SampleRate);
}
