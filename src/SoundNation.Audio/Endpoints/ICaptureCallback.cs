using NAudio.CoreAudioApi;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What a recording device calls, on its own thread.
/// </summary>
internal interface ICaptureCallback
{
    /// <summary>Takes a packet. The real-time rules apply.</summary>
    /// <param name="interleaved">Interleaved stereo at 48 kHz.</param>
    /// <param name="flags">What Windows says about the packet.</param>
    /// <param name="devicePosition">The device's position at the packet's start.</param>
    /// <param name="captureTime">When its first sample was recorded: the performance counter in 100 ns units.</param>
    void OnPacket(ReadOnlySpan<float> interleaved, AudioClientBufferFlags flags, long devicePosition, long captureTime);

    /// <summary>Tells that the stream has ended, by itself or because it was closed.</summary>
    /// <param name="exception">Why it ended by itself, or <see langword="null"/>.</param>
    void OnStopped(Exception? exception);
}
