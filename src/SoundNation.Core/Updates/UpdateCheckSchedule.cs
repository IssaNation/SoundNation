namespace SoundNation.Core.Updates;

/// <summary>
/// When to check for updates: never sooner than a delay after the program starts (so the check
/// costs nothing at startup), and at most once per interval across restarts.
/// </summary>
public sealed class UpdateCheckSchedule
{
    /// <summary>
    /// The default wait after the program starts: 60 seconds.
    /// </summary>
    public static readonly TimeSpan DefaultStartupDelay = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The default shortest time between two checks: 24 hours.
    /// </summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(24);

    private readonly TimeProvider _clock;
    private readonly DateTimeOffset _startedAt;

    /// <summary>
    /// Creates the schedule with the default delay and interval. The program's start time is taken
    /// from <paramref name="clock"/> now.
    /// </summary>
    /// <param name="clock">The clock.</param>
    public UpdateCheckSchedule(TimeProvider clock)
        : this(clock, DefaultStartupDelay, DefaultInterval)
    {
    }

    /// <summary>
    /// Creates the schedule. The program's start time is taken from <paramref name="clock"/> now.
    /// </summary>
    /// <param name="clock">The clock.</param>
    /// <param name="startupDelay">How long to wait after the program starts.</param>
    /// <param name="interval">The shortest time between two checks.</param>
    public UpdateCheckSchedule(TimeProvider clock, TimeSpan startupDelay, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(startupDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        _clock = clock;
        _startedAt = clock.GetUtcNow();
        StartupDelay = startupDelay;
        Interval = interval;
    }

    /// <summary>
    /// Gets how long to wait after the program starts.
    /// </summary>
    public TimeSpan StartupDelay { get; }

    /// <summary>
    /// Gets the shortest time between two checks.
    /// </summary>
    public TimeSpan Interval { get; }

    /// <summary>
    /// Gets when the next check is due.
    /// </summary>
    /// <param name="lastCheckUtc">When the last check was attempted, or <see langword="null"/> if never.</param>
    /// <returns>The earliest time the next check may run.</returns>
    public DateTimeOffset NextCheckAt(DateTimeOffset? lastCheckUtc)
    {
        var due = _startedAt + StartupDelay;

        // A last check in the future means the clock was set back; ignore it rather than wait for it.
        if (lastCheckUtc is { } last && last <= _clock.GetUtcNow())
        {
            var next = last + Interval;
            if (next > due)
            {
                due = next;
            }
        }

        return due;
    }

    /// <summary>
    /// Gets how long to wait from now until the next check is due.
    /// </summary>
    /// <param name="lastCheckUtc">When the last check was attempted, or <see langword="null"/> if never.</param>
    /// <returns>The wait; zero when a check is due now.</returns>
    public TimeSpan DelayUntilNextCheck(DateTimeOffset? lastCheckUtc)
    {
        var delay = NextCheckAt(lastCheckUtc) - _clock.GetUtcNow();
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }
}
