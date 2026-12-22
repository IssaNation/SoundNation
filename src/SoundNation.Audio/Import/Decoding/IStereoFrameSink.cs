namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Takes the converted sound, block by block: 48 kHz interleaved stereo.
/// </summary>
internal interface IStereoFrameSink
{
    void Write(ReadOnlySpan<float> interleavedStereo);
}
