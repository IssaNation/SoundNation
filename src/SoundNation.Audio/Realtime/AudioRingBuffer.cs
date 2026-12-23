namespace SoundNation.Audio.Realtime;

/// <summary>
/// A bounded, lock-free ring of interleaved stereo frames for exactly one writer thread and one
/// reader thread. Neither side allocates or waits: the writer stores what fits, the reader takes
/// what is there. Each frame carries the time it was recorded, so that the reader can tell how old it is.
/// </summary>
internal sealed class AudioRingBuffer
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    private readonly float[] _samples;
    private readonly long[] _times;

    // Frame counters that only grow. The writer owns _written and the reader owns _read; each
    // publishes its own with a volatile write after touching the samples.
    private long _written;
    private long _read;
    private bool _readerClosed;

    // The voice session of what the writer writes now, where in the stream that session starts, and how much
    // older than usual its audio may be.
    private int _session;
    private long _sessionStart;
    private long _sessionLatency;

    public AudioRingBuffer(int capacityFrames)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacityFrames, 1);
        CapacityFrames = capacityFrames;
        _samples = new float[capacityFrames * Channels];
        _times = new long[capacityFrames];
    }

    public int CapacityFrames { get; }

    /// <summary>
    /// Gets the frames waiting to be read. Exact on the reader thread; a snapshot elsewhere.
    /// </summary>
    public int AvailableToRead => (int)(Volatile.Read(ref _written) - Volatile.Read(ref _read));

    /// <summary>
    /// Gets a value indicating whether the reader has stopped for good, so that the writer can skip
    /// the ring instead of filling it and counting every write after that as an overflow.
    /// </summary>
    public bool IsReaderClosed => Volatile.Read(ref _readerClosed);

    /// <summary>
    /// Marks the ring as no longer read, for example because the output reading it has stopped. Any thread.
    /// </summary>
    public void CloseReader() => Volatile.Write(ref _readerClosed, true);

    /// <summary>
    /// Gets the voice session of the frames being written. Exact on the writer thread; a snapshot elsewhere.
    /// </summary>
    public int Session => Volatile.Read(ref _session);

    /// <summary>
    /// Gets the time the current session's source itself takes, by which its audio is older. Reader thread
    /// only, once it has entered the session.
    /// </summary>
    public long SessionLatency => Volatile.Read(ref _sessionLatency);

    /// <summary>
    /// Marks everything written so far as belonging to an older voice session. Writer thread only.
    /// </summary>
    /// <param name="session">The session of what is written from now on.</param>
    /// <param name="latency">The time its source itself takes, in <see cref="AudioClock"/> units.</param>
    public void MarkSession(int session, long latency = 0)
    {
        // The position first: a reader that sees the new session then sees its start, or a later one.
        Volatile.Write(ref _sessionStart, _written);
        Volatile.Write(ref _sessionLatency, latency);
        Volatile.Write(ref _session, session);
    }

    /// <summary>
    /// Discards every frame written before <paramref name="session"/> began. Reader thread only.
    /// </summary>
    /// <returns><see langword="false"/> while the writer has not reached that session.</returns>
    public bool TryEnterSession(int session)
    {
        if (Volatile.Read(ref _session) != session)
        {
            return false;
        }

        var start = Volatile.Read(ref _sessionStart);
        if (start > _read)
        {
            Volatile.Write(ref _read, start);
        }

        return true;
    }

    /// <summary>
    /// Writes as many whole frames as fit. Writer thread only.
    /// </summary>
    /// <param name="interleaved">Interleaved stereo samples.</param>
    /// <param name="captureTime">When the first of them was recorded, on the <see cref="AudioClock"/>.</param>
    /// <returns>The number of frames written; fewer than offered when the ring is full.</returns>
    public int Write(ReadOnlySpan<float> interleaved, long captureTime)
    {
        var frames = Store(interleaved);
        for (var frame = 0; frame < frames; frame++)
        {
            _times[(int)((_written + frame) % CapacityFrames)] = captureTime + AudioClock.FromFrames(frame);
        }

        Volatile.Write(ref _written, _written + frames);
        return frames;
    }

    /// <summary>
    /// Writes as many whole frames as fit, each with a time of its own. Writer thread only.
    /// </summary>
    /// <param name="interleaved">Interleaved stereo samples.</param>
    /// <param name="times">When each frame was recorded, on the <see cref="AudioClock"/>; as many as there are frames.</param>
    /// <returns>The number of frames written; fewer than offered when the ring is full.</returns>
    public int Write(ReadOnlySpan<float> interleaved, ReadOnlySpan<long> times)
    {
        var frames = Store(interleaved);
        for (var frame = 0; frame < frames; frame++)
        {
            _times[(int)((_written + frame) % CapacityFrames)] = times[frame];
        }

        Volatile.Write(ref _written, _written + frames);
        return frames;
    }

    /// <summary>
    /// Reads up to <paramref name="destination"/>'s length in whole frames. Reader thread only.
    /// </summary>
    /// <param name="destination">Receives the samples.</param>
    /// <param name="times">Receives when each frame was recorded; at least as many as there are frames.</param>
    /// <returns>The number of frames read.</returns>
    public int Read(Span<float> destination, Span<long> times)
    {
        var read = _read;
        var frames = Math.Min((int)(Volatile.Read(ref _written) - read), destination.Length / Channels);
        if (frames <= 0)
        {
            return 0;
        }

        var start = (int)(read % CapacityFrames);
        var firstPart = Math.Min(frames, CapacityFrames - start);
        _samples.AsSpan(start * Channels, firstPart * Channels).CopyTo(destination);
        _samples.AsSpan(0, (frames - firstPart) * Channels).CopyTo(destination[(firstPart * Channels)..]);
        _times.AsSpan(start, firstPart).CopyTo(times);
        _times.AsSpan(0, frames - firstPart).CopyTo(times[firstPart..]);

        Volatile.Write(ref _read, read + frames);
        return frames;
    }

    /// <summary>
    /// Discards the frames recorded before <paramref name="notBefore"/>, with everything written before them.
    /// Reader thread only.
    /// </summary>
    public void SkipOlderThan(long notBefore)
    {
        // Backwards, because the times need not only grow: what a voice changer returns is older than the
        // silence that was written while it returned nothing.
        for (var last = Volatile.Read(ref _written) - 1; last >= _read; last--)
        {
            if (_times[(int)(last % CapacityFrames)] < notBefore)
            {
                Volatile.Write(ref _read, last + 1);
                return;
            }
        }
    }

    /// <summary>
    /// Discards up to <paramref name="frames"/> frames. Reader thread only.
    /// </summary>
    /// <returns>The number of frames discarded.</returns>
    public int Skip(int frames)
    {
        var read = _read;
        frames = Math.Min(frames, (int)(Volatile.Read(ref _written) - read));
        if (frames <= 0)
        {
            return 0;
        }

        Volatile.Write(ref _read, read + frames);
        return frames;
    }

    // Copies the samples that fit to where they belong. The reader does not see them before _written has moved on.
    private int Store(ReadOnlySpan<float> interleaved)
    {
        var free = CapacityFrames - (int)(_written - Volatile.Read(ref _read));
        var frames = Math.Min(free, interleaved.Length / Channels);
        if (frames <= 0)
        {
            return 0;
        }

        var start = (int)(_written % CapacityFrames);
        var firstPart = Math.Min(frames, CapacityFrames - start);
        interleaved[..(firstPart * Channels)].CopyTo(_samples.AsSpan(start * Channels));
        interleaved.Slice(firstPart * Channels, (frames - firstPart) * Channels).CopyTo(_samples);
        return frames;
    }
}
