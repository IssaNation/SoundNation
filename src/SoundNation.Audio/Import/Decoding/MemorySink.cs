namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Collects the converted sound in memory. It grows with what is written, so a file never decides how
/// much is allocated; a caller that knows the length avoids the growing.
/// </summary>
internal sealed class MemorySink : IStereoFrameSink
{
    private readonly SampleBuffer _samples;

    public MemorySink(long? expectedFrames)
    {
        var frames = expectedFrames is > 0 ? expectedFrames.Value : AudioEngineFormat.SampleRate;
        _samples = new SampleBuffer(checked((int)(frames * AudioEngineFormat.ChannelCount)));
    }

    public void Write(ReadOnlySpan<float> interleavedStereo) => _samples.Append(interleavedStereo);

    /// <summary>Hands over the samples. The sink must not be used afterwards.</summary>
    public SampleBuffer Finish()
    {
        _samples.Trim();
        return _samples;
    }
}
