using System.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// Puts the machine and the garbage collector under load during a soak, to see whether the audio
/// threads keep up: busy threads on at most half the logical processors, and a thread that allocates
/// 256 MB/s of short- and medium-lived garbage (about 64 MB stays alive) and forces a full, blocking,
/// compacting collection every two seconds. That is far more than the app itself should ever do.
/// All load threads run at below-normal priority.
/// </summary>
internal sealed class SyntheticLoad : IDisposable
{
    /// <summary>Load runs for at most this long, so that a soak never ties up the machine for long.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan ForcedCollectionInterval = TimeSpan.FromSeconds(2);

    // The churn keeps about RetainedSlots * MaxAllocationBytes / 2 alive, so collections have real work to do.
    private const int RetainedSlots = 4096;
    private const int MaxAllocationBytes = 32 * 1024;
    private const long AllocationBytesPerSecond = 256L * 1024 * 1024;

    private readonly List<Thread> _threads = [];
    private volatile bool _stopping;

    private SyntheticLoad(int cpuThreads, bool churnGarbage)
    {
        CpuThreads = cpuThreads;
        ChurnsGarbage = churnGarbage;
        for (var i = 0; i < cpuThreads; i++)
        {
            _threads.Add(new Thread(Spin) { IsBackground = true, Name = $"Lab CPU load {i + 1}", Priority = ThreadPriority.BelowNormal });
        }

        if (churnGarbage)
        {
            _threads.Add(new Thread(Churn) { IsBackground = true, Name = "Lab GC churn", Priority = ThreadPriority.BelowNormal });
        }
    }

    public int CpuThreads { get; }

    public bool ChurnsGarbage { get; }

    /// <summary>Gets the number of load threads allowed: half the logical processors, including the churn thread.</summary>
    public static int MaxThreads => Math.Max(1, Environment.ProcessorCount / 2);

    public static SyntheticLoad Start(bool cpu, bool churnGarbage)
    {
        var cpuThreads = cpu ? MaxThreads - (churnGarbage ? 1 : 0) : 0;
        var load = new SyntheticLoad(cpuThreads, churnGarbage);
        foreach (var thread in load._threads)
        {
            thread.Start();
        }

        return load;
    }

    public void Dispose()
    {
        _stopping = true;
        foreach (var thread in _threads)
        {
            thread.Join();
        }
    }

    private void Spin()
    {
        var x = 1.0;
        while (!_stopping)
        {
            for (var i = 0; i < 100_000; i++)
            {
                x = Math.Sqrt(x + i) * 1.0000001;
            }
        }

        GC.KeepAlive(x);
    }

    private void Churn()
    {
        var random = new Random(12345);
        var retained = new byte[RetainedSlots][];
        var clock = Stopwatch.StartNew();
        var allocated = 0L;
        var lastForced = Environment.TickCount64;
        while (!_stopping)
        {
            // Hold the rate: allocate what this moment's budget allows, then rest.
            if (allocated > clock.Elapsed.TotalSeconds * AllocationBytesPerSecond)
            {
                Thread.Sleep(1);
                continue;
            }

            for (var i = 0; i < 64; i++)
            {
                // Most allocations die at once; one in eight replaces a retained one and lives a while.
                var garbage = new byte[random.Next(16, MaxAllocationBytes)];
                garbage[0] = 1;
                allocated += garbage.Length;
                if ((i & 7) == 0)
                {
                    retained[random.Next(RetainedSlots)] = garbage;
                }
            }

            if (Environment.TickCount64 - lastForced >= ForcedCollectionInterval.TotalMilliseconds)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                lastForced = Environment.TickCount64;
            }
        }

        GC.KeepAlive(retained);
    }
}
