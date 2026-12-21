using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace SoundNation.Core.Tests.Updates;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that also records when each timer is due (by the wall clock), so a
/// test can wait until the code under test is really waiting for a given time before it moves the
/// clock. <see cref="Sleep"/> moves the wall clock without the timers, as a PC's sleep does.
/// </summary>
internal sealed class TestClock : TimeProvider
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _inner;
    private readonly ConcurrentQueue<DateTimeOffset> _dueTimes = new();
    private long _sleptTicks;

    public TestClock(DateTimeOffset start) => _inner = new FakeTimeProvider(start);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _sleptTicks));

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new RecordingTimer(_inner.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan), this);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>
    /// Moves the clock forward, firing the timers that come due on this thread.
    /// </summary>
    public void Advance(TimeSpan by) => _inner.Advance(by);

    /// <summary>
    /// Moves the wall clock forward without firing or moving any timer. On Windows, timers count only
    /// the time the PC is awake, so this is what a sleep or hibernation looks like to the program.
    /// </summary>
    public void Sleep(TimeSpan duration) => Interlocked.Add(ref _sleptTicks, duration.Ticks);

    /// <summary>
    /// Waits, in real time, until a timer has been set to fire at <paramref name="dueAt"/>.
    /// </summary>
    public async Task WaitForTimerAsync(DateTimeOffset dueAt)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!_dueTimes.Contains(dueAt))
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"No timer was set for {dueAt:O}. Timers: {string.Join(", ", _dueTimes.Select(time => time.ToString("O")))}");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private void Record(TimeSpan dueTime)
    {
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            _dueTimes.Enqueue(GetUtcNow() + dueTime);
        }
    }

    private sealed class RecordingTimer(ITimer inner, TestClock owner) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            owner.Record(dueTime);
            return inner.Change(dueTime, period);
        }

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
