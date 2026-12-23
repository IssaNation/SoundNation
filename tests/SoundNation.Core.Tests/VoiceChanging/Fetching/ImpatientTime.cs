using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

/// <summary>
/// A clock on which every pause is over at once, but a server never says nothing for too long unless a test wants that.
/// </summary>
internal sealed class ImpatientTime : TimeProvider
{
    /// <summary>Gets the pauses there were.</summary>
    public List<TimeSpan> Pauses { get; } = [];

    /// <summary>Gets or sets a value indicating whether the servers are given up at once.</summary>
    public bool IsSilent { get; set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime == FileFetcher.SilenceLimit)
        {
            var timer = new SilenceTimer(base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period), IsSilent);
            timer.Change(dueTime, period);
            return timer;
        }

        Pauses.Add(dueTime);
        return base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    private sealed class SilenceTimer(ITimer timer, bool isSilent) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) =>
            timer.Change(isSilent && dueTime == FileFetcher.SilenceLimit ? TimeSpan.FromMilliseconds(20) : Timeout.InfiniteTimeSpan, period);

        public void Dispose() => timer.Dispose();

        public ValueTask DisposeAsync() => timer.DisposeAsync();
    }
}
