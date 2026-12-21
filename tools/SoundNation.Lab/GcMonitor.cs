namespace SoundNation.Lab;

/// <summary>
/// Tracks garbage collections in the Lab process during a soak: counts per generation, the total
/// pause time and the longest pause seen. Each collection suspends every managed thread, the audio
/// threads included, so a pause longer than the output's headroom is an audible gap.
/// </summary>
/// <remarks>
/// The runtime only remembers the latest collection of each kind, so a background thread samples them
/// every 10 ms. A burst of quick gen-0 collections can be missed; the long ones (full, blocking) are
/// rare enough to be caught. The totals come from the runtime and are exact.
/// </remarks>
internal sealed class GcMonitor : IDisposable
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(10);

    private readonly Thread _thread;
    private readonly long[] _lastIndex = new long[3];
    private volatile bool _stopping;
    private long _maxPauseTicks;
    private long _windowMaxPauseTicks;
    private int _maxPauseGeneration = -1;

    public GcMonitor()
    {
        _thread = new Thread(Sample) { IsBackground = true, Name = "Lab GC monitor" };
        _thread.Start();
    }

    /// <summary>Gets the longest pause seen since the start.</summary>
    public TimeSpan MaxPause => TimeSpan.FromTicks(Volatile.Read(ref _maxPauseTicks));

    /// <summary>Gets the generation of the collection with the longest pause.</summary>
    public int MaxPauseGeneration => Volatile.Read(ref _maxPauseGeneration);

    /// <summary>Returns the longest pause seen since the last call and starts a new window.</summary>
    public TimeSpan TakeWindowMaxPause() => TimeSpan.FromTicks(Interlocked.Exchange(ref _windowMaxPauseTicks, 0));

    public static GcCounts ReadCounts() => new(
        GC.CollectionCount(0),
        GC.CollectionCount(1),
        GC.CollectionCount(2),
        GC.GetTotalPauseDuration());

    public void Dispose()
    {
        _stopping = true;
        _thread.Join();
    }

    private void Sample()
    {
        GCKind[] kinds = [GCKind.Ephemeral, GCKind.FullBlocking, GCKind.Background];
        while (!_stopping)
        {
            for (var k = 0; k < kinds.Length; k++)
            {
                var info = GC.GetGCMemoryInfo(kinds[k]);
                if (info.Index == 0 || info.Index == _lastIndex[k])
                {
                    continue;
                }

                _lastIndex[k] = info.Index;
                var pause = TimeSpan.Zero;
                foreach (var duration in info.PauseDurations)
                {
                    pause += duration;
                }

                if (pause.Ticks > _windowMaxPauseTicks)
                {
                    Volatile.Write(ref _windowMaxPauseTicks, pause.Ticks);
                }

                if (pause.Ticks > _maxPauseTicks)
                {
                    Volatile.Write(ref _maxPauseTicks, pause.Ticks);
                    Volatile.Write(ref _maxPauseGeneration, info.Generation);
                }
            }

            Thread.Sleep(SampleInterval);
        }
    }
}
