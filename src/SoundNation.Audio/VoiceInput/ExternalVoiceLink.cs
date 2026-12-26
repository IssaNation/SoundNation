using System.Diagnostics.CodeAnalysis;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// The two block queues between the capture thread and one start of an <see cref="IExternalVoiceTransport"/>.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A transport that was given up may still wait on the event; its finalizer closes it.")]
internal sealed class ExternalVoiceLink : IExternalVoiceLink
{
    // Two seconds each way: more than the longest delay (1 s) and what a voice changer may give back at once.
    private const int CapacityBlocks = 200;

    private readonly VoiceSession _session;
    private readonly TimeProvider _time;
    private readonly AutoResetEvent _inputAvailable = new(false);
    private bool _closed;
    private HealthReport _health = new(ExternalSourceHealth.Starting, null);

    public ExternalVoiceLink(VoiceSession session, int epoch, TimeSpan delay, TimeProvider time)
    {
        _session = session;
        _time = time;
        Epoch = epoch;
        Delay = delay;
    }

    /// <summary>
    /// Gets which capture threads may use the link. It goes up whenever one had to be given up, and that one
    /// keeps the old number, so it can neither read nor write a link made after it.
    /// </summary>
    public int Epoch { get; }

    /// <summary>Gets how long after an input block its output block is played.</summary>
    public TimeSpan Delay { get; }

    /// <summary>Gets the changed blocks. The capture thread is their only reader.</summary>
    public VoiceBlockRing Output { get; } = new(CapacityBlocks);

    /// <summary>Gets the transport's last word about itself.</summary>
    public HealthReport Health => Volatile.Read(ref _health);

    /// <inheritdoc/>
    public uint Session => (uint)_session.Id;

    /// <inheritdoc/>
    public WaitHandle InputAvailable => _inputAvailable;

    private VoiceBlockRing Input { get; } = new(CapacityBlocks);

    /// <summary>Hands a microphone block to the transport. Capture thread only.</summary>
    /// <returns><see langword="false"/> when the transport has not read for two seconds.</returns>
    public bool TrySubmit(in VoiceBlockHeader header, ReadOnlySpan<float> samples)
    {
        var written = Input.TryWrite(header, samples);

        // Setting an event is the one system call here. It never waits, and takes under a microsecond.
        _inputAvailable.Set();
        return written;
    }

    /// <inheritdoc/>
    public bool TryReadInput(out VoiceBlockHeader header, Span<float> samples)
    {
        if (samples.Length < VoiceBlockFormat.FrameCount)
        {
            throw new ArgumentException($"A block has {VoiceBlockFormat.FrameCount} samples.", nameof(samples));
        }

        while (!Volatile.Read(ref _closed) && Input.TryPeek(out header))
        {
            if (header.Session == Session)
            {
                Input.Read(samples);
                return true;
            }

            Input.Skip();
        }

        header = default;
        return false;
    }

    /// <inheritdoc/>
    public bool TryWriteOutput(in VoiceBlockHeader header, ReadOnlySpan<float> samples)
    {
        if (samples.Length != VoiceBlockFormat.FrameCount)
        {
            throw new ArgumentException($"A block has {VoiceBlockFormat.FrameCount} samples.", nameof(samples));
        }

        return !Volatile.Read(ref _closed) && Output.TryWrite(header, samples);
    }

    /// <inheritdoc/>
    public void BeginSession()
    {
        if (!Volatile.Read(ref _closed))
        {
            _session.Begin(AudioClock.Now(_time));
        }
    }

    /// <inheritdoc/>
    public void ReportHealth(ExternalSourceHealth health, string? detail = null) =>
        Volatile.Write(ref _health, new HealthReport(health, detail));

    /// <summary>Cuts the transport off: from here on it gets nothing and can write nothing.</summary>
    public void Close()
    {
        Volatile.Write(ref _closed, true);

        // Wakes a transport that waits for input.
        _inputAvailable.Set();
    }

    internal sealed record HealthReport(ExternalSourceHealth Health, string? Detail);
}
