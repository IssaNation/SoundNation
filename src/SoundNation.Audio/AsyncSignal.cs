namespace SoundNation.Audio;

/// <summary>
/// Wakes one waiting loop. Setting it while nobody waits is remembered, however often it is set.
/// Control side only: it takes a short lock.
/// </summary>
internal sealed class AsyncSignal(TimeProvider time)
{
    private readonly Lock _gate = new();
    private bool _isSet;
    private TaskCompletionSource? _waiter;
    private long _dueAt;

    /// <summary>
    /// Checks whether the loop waits with nothing to do now: no signal, and no wait that is over. For tests,
    /// whose clock stands still in between.
    /// </summary>
    public bool IsWaiting()
    {
        lock (_gate)
        {
            if (_waiter is null || _isSet)
            {
                return false;
            }

            if (time.GetTimestamp() < _dueAt)
            {
                return true;
            }

            // The clock may have been moved while the wait began, between reading it and starting the timer.
            // The timer is then late by that much, and with a clock that stands still it would never come.
            _waiter.TrySetResult();
            return false;
        }
    }

    public void Set()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            _isSet = true;
            waiter = _waiter;
        }

        waiter?.TrySetResult();
    }

    /// <summary>Waits until the signal is set or the time is up, and clears it.</summary>
    /// <param name="timeout">The longest wait, or <see langword="null"/> for no limit.</param>
    public async Task WaitAsync(TimeSpan? timeout)
    {
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelDelay = new CancellationTokenSource();

        // Read before the timer starts, so that IsWaiting never takes a wait that is over for one that goes on.
        var dueAt = timeout is { } wait ? time.GetTimestamp() + (long)(wait.TotalSeconds * time.TimestampFrequency) : long.MaxValue;
        var delay = timeout is { } limit ? Task.Delay(limit > TimeSpan.Zero ? limit : TimeSpan.Zero, time, cancelDelay.Token) : null;
        lock (_gate)
        {
            if (_isSet)
            {
                waiter.TrySetResult();
            }

            _waiter = waiter;
            _dueAt = dueAt;
        }

        await (delay is null ? waiter.Task : Task.WhenAny(waiter.Task, delay)).ConfigureAwait(false);
        await cancelDelay.CancelAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _isSet = false;
            _waiter = null;
        }
    }
}
