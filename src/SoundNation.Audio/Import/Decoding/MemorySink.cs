namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Collects the converted sound in memory. It grows with what is written, so a file never decides how
/// much is allocated; a caller that knows the length avoids the final copy.
/// </summary>
internal sealed class MemorySink : IStereoFrameSink
{
    // 1 s of stereo, 384 KB.
    private const int BlockLength = AudioEngineFormat.SampleRate * AudioEngineFormat.ChannelCount;

    private readonly List<float[]> _full = [];
    private float[] _current;
    private int _used;

    public MemorySink(long? expectedFrames)
    {
        _current = new float[expectedFrames is > 0 ? checked((int)(expectedFrames.Value * AudioEngineFormat.ChannelCount)) : BlockLength];
    }

    public void Write(ReadOnlySpan<float> interleavedStereo)
    {
        while (!interleavedStereo.IsEmpty)
        {
            if (_used == _current.Length)
            {
                _full.Add(_current);
                _current = new float[BlockLength];
                _used = 0;
            }

            var count = Math.Min(interleavedStereo.Length, _current.Length - _used);
            interleavedStereo[..count].CopyTo(_current.AsSpan(_used));
            _used += count;
            interleavedStereo = interleavedStereo[count..];
        }
    }

    /// <summary>Hands over the samples. The sink must not be used afterwards.</summary>
    public float[] ToArray()
    {
        if (_full.Count == 0 && _used == _current.Length)
        {
            return _current;
        }

        var result = new float[_full.Sum(block => (long)block.Length) + _used];
        var at = 0;
        foreach (var block in _full)
        {
            block.CopyTo(result, at);
            at += block.Length;
        }

        _current.AsSpan(0, _used).CopyTo(result.AsSpan(at));
        return result;
    }
}
