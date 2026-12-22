namespace SoundNation.Audio;

/// <summary>
/// How often one of the engine's devices opened, failed and went away, since the engine started or since
/// <see cref="IAudioEngine.ResetStatistics"/>. None of this counts as a glitch.
/// </summary>
public readonly record struct EndpointStatistics
{
    /// <summary>Gets the device's current state.</summary>
    public EndpointStatus Status { get; init; }

    /// <summary>Gets the number of times the device was opened.</summary>
    public long Opens { get; init; }

    /// <summary>Gets the number of times the device stopped on its own while it was running.</summary>
    public long Losses { get; init; }

    /// <summary>Gets the number of times opening the device failed or took too long.</summary>
    public long OpenFailures { get; init; }

    /// <summary>Gets the total time the device was open.</summary>
    public TimeSpan RunningTime { get; init; }

    internal EndpointStatistics Add(in EndpointStatistics other, int sign = 1) => this with
    {
        Opens = Opens + (sign * other.Opens),
        Losses = Losses + (sign * other.Losses),
        OpenFailures = OpenFailures + (sign * other.OpenFailures),
        RunningTime = RunningTime + (sign * other.RunningTime),
    };
}
