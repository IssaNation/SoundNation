namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// A bounded, lock-free queue of voice blocks for exactly one writer thread and one reader thread. The
/// samples are copied in and out; nothing is allocated after construction.
/// </summary>
internal sealed class VoiceBlockRing
{
    private readonly VoiceBlockHeader[] _headers;
    private readonly float[] _samples;

    // Each only grows and is written by its own side: the reader owns _head, the writer _tail.
    private long _head;
    private long _tail;

    public VoiceBlockRing(int capacity)
    {
        _headers = new VoiceBlockHeader[capacity];
        _samples = new float[capacity * VoiceBlockFormat.FrameCount];
    }

    /// <summary>Gets the number of waiting blocks. Exact on the reader thread; a snapshot elsewhere.</summary>
    public int Count => (int)(Volatile.Read(ref _tail) - Volatile.Read(ref _head));

    /// <summary>Adds a block. Writer thread only.</summary>
    /// <returns><see langword="false"/> when the ring is full.</returns>
    public bool TryWrite(in VoiceBlockHeader header, ReadOnlySpan<float> samples)
    {
        var tail = _tail;
        if (tail - Volatile.Read(ref _head) >= _headers.Length)
        {
            return false;
        }

        var slot = (int)(tail % _headers.Length);
        _headers[slot] = header;
        samples[..VoiceBlockFormat.FrameCount].CopyTo(_samples.AsSpan(slot * VoiceBlockFormat.FrameCount));
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    /// <summary>Looks at the oldest block's header without taking it. Reader thread only.</summary>
    public bool TryPeek(out VoiceBlockHeader header)
    {
        if (Count == 0)
        {
            header = default;
            return false;
        }

        header = _headers[_head % _headers.Length];
        return true;
    }

    /// <summary>Takes the oldest block. Reader thread only, and only after <see cref="TryPeek"/> found one.</summary>
    public void Read(Span<float> samples)
    {
        var slot = (int)(_head % _headers.Length);
        _samples.AsSpan(slot * VoiceBlockFormat.FrameCount, VoiceBlockFormat.FrameCount).CopyTo(samples);
        Skip();
    }

    /// <summary>Drops the oldest block. Reader thread only, and only after <see cref="TryPeek"/> found one.</summary>
    public void Skip() => Volatile.Write(ref _head, _head + 1);
}
