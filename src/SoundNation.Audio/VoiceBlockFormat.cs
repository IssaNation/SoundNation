namespace SoundNation.Audio;

/// <summary>
/// The fixed format of the audio blocks exchanged with an <see cref="IExternalVoiceTransport"/>: 10 ms of
/// mono 32-bit float at 48 kHz, nominally between -1 and 1.
/// </summary>
public static class VoiceBlockFormat
{
    /// <summary>The version of the block format, in every <see cref="VoiceBlockHeader"/>.</summary>
    public const ushort Version = 1;

    /// <summary>The sample rate in hertz.</summary>
    public const int SampleRate = 48000;

    /// <summary>The number of samples in a block.</summary>
    public const int FrameCount = 480;
}
