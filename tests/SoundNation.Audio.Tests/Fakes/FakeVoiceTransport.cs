namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// A voice changer that works in chunks, as real ones do: it collects a chunk of input, takes its time,
/// and hands back the whole chunk at once at half the level. The test calls <see cref="Tick"/> every 10 ms.
/// </summary>
internal sealed class FakeVoiceTransport(int chunkBlocks = 1) : IExternalVoiceTransport
{
    /// <summary>What it does to every sample.</summary>
    public const float Gain = 0.5f;

    private readonly List<(VoiceBlockHeader Header, float[] Samples)> _chunk = [];
    private readonly Queue<(int DueTick, List<(VoiceBlockHeader Header, float[] Samples)> Blocks)> _working = [];
    private readonly int _chunkFrames = chunkBlocks * VoiceBlockFormat.FrameCount;
    private int _tick;

    public int ChunkFrames
    {
        get
        {
            TimingReads++;
            TimingGate.Pass();
            return TimingError is { } error ? throw error : _chunkFrames;
        }

        init => _chunkFrames = value;
    }

    public TimeSpan MaxLatency { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets or sets how many ticks a chunk takes, given the chunk's number.</summary>
    public Func<int, int> ProcessingTicks { get; set; } = _ => 1;

    /// <summary>Gets or sets a change made to each output block, or <see langword="null"/> to lose it.</summary>
    public Func<VoiceBlockHeader, float[], VoiceBlockHeader?> Alter { get; set; } = (header, _) => header;

    /// <summary>Gets or sets a value indicating whether it hangs: it neither reads nor writes.</summary>
    public bool IsFrozen { get; set; }

    public Exception? ConnectError { get; set; }

    /// <summary>Gets or sets what its properties fail with.</summary>
    public Exception? TimingError { get; set; }

    public HangingGate TimingGate { get; } = new();

    /// <summary>Gets how often it was asked for its timing.</summary>
    public int TimingReads { get; private set; }

    public HangingGate DisconnectGate { get; } = new();

    public IExternalVoiceLink? Link { get; private set; }

    public int Connects { get; private set; }

    public int Disconnects { get; private set; }

    /// <summary>Gets every input block's header, in order.</summary>
    public List<VoiceBlockHeader> Received { get; } = [];

    public int Chunks { get; private set; }

    public void Connect(IExternalVoiceLink link)
    {
        Connects++;
        if (ConnectError is { } error)
        {
            throw error;
        }

        Link = link;
        link.ReportHealth(ExternalSourceHealth.Ready);
    }

    public void Disconnect()
    {
        Disconnects++;
        DisconnectGate.Pass();
    }

    public void Tick()
    {
        _tick++;
        if (IsFrozen || Link is not { } link)
        {
            return;
        }

        var samples = new float[VoiceBlockFormat.FrameCount];
        while (link.TryReadInput(out var header, samples))
        {
            Received.Add(header);
            if ((header.Marks & VoiceBlockMarks.SessionStart) != 0)
            {
                // The rule every voice changer must follow: forget everything heard before.
                _chunk.Clear();
                _working.Clear();
            }

            _chunk.Add((header, [.. samples.Select(sample => sample * Gain)]));
            if (_chunk.Count * VoiceBlockFormat.FrameCount == _chunkFrames)
            {
                _working.Enqueue((_tick + ProcessingTicks(Chunks++), [.. _chunk]));
                _chunk.Clear();
            }
        }

        while (_working.TryPeek(out var work) && work.DueTick <= _tick)
        {
            _working.Dequeue();
            foreach (var (header, block) in work.Blocks)
            {
                if (Alter(header, block) is { } altered)
                {
                    link.TryWriteOutput(altered, block);
                }
            }
        }
    }
}
