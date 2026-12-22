namespace SoundNation.Audio.Realtime;

/// <summary>
/// A bounded, lock-free ring of interleaved stereo frames for exactly one writer thread and one
/// reader thread. Neither side allocates or waits: the writer stores what fits, the reader takes
/// what is there.
/// </summary>
internal sealed class AudioRingBuffer
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    private readonly float[] _samples;

    // Frame counters that only grow. The writer owns _written and the reader owns _read; each
    // publishes its own with a volatile write after touching the samples.
    private long _written;
    private long _read;
    private bool _readerClosed;

    // The voice session of what the writer writes now, and where in the stream that session starts.
    private int _session;
    private long _sessionStart;

    public AudioRingBuffer(int capacityFrames)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacityFrames, 1);
        CapacityFrames = capacityFrames;
        _samples = new float[capacityFrames * Channels];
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
    /// Marks everything written so far as belonging to an older voice session. Writer thread only.
    /// </summary>
    public void MarkSession(int session)
    {
        // The position first: a reader that sees the new session then sees its start, or a later one.
        Volatile.Write(ref _sessionStart, _written);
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
    /// <returns>The number of frames written; fewer than offered when the ring is full.</returns>
    public int Write(ReadOnlySpan<float> interleaved)
    {
        var written = _written;
        var free = CapacityFrames - (int)(written - Volatile.Read(ref _read));
        var frames = Math.Min(free, interleaved.Length / Channels);
        if (frames <= 0)
        {
            return 0;
        }

        var start = (int)(written % CapacityFrames);
        var firstPart = Math.Min(frames, CapacityFrames - start);
        interleaved[..(firstPart * Channels)].CopyTo(_samples.AsSpan(start * Channels));
        interleaved.Slice(firstPart * Channels, (frames - firstPart) * Channels).CopyTo(_samples);

        Volatile.Write(ref _written, written + frames);
        return frames;
    }

    /// <summary>
    /// Reads up to <paramref name="destination"/>'s length in whole frames. Reader thread only.
    /// </summary>
    /// <returns>The number of frames read.</returns>
    public int Read(Span<float> destination)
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

        Volatile.Write(ref _read, read + frames);
        return frames;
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
}
