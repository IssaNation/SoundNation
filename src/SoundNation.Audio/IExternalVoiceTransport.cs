namespace SoundNation.Audio;

/// <summary>
/// Carries microphone audio to a voice changer and the changed voice back. Stage 2 implements it for the
/// helper process.
/// </summary>
/// <remarks>
/// The rules for the audio itself are on <see cref="IExternalVoiceLink"/>. The engine calls everything here on a
/// pool thread, one call after the other, and gives up on a call after two seconds. It reads the two
/// properties once, before <see cref="Connect"/>, and keeps the values for as long as it uses the transport.
/// </remarks>
public interface IExternalVoiceTransport
{
    /// <summary>
    /// Gets the number of samples the voice changer processes at a time, and so delivers at once: a
    /// multiple of <see cref="VoiceBlockFormat.FrameCount"/>, up to 24000 (500 ms).
    /// </summary>
    int ChunkFrames { get; }

    /// <summary>
    /// Gets the longest time from an input block to its output block in normal running, up to one second.
    /// It includes the wait for the rest of the chunk, so it cannot be shorter than <see cref="ChunkFrames"/>.
    /// </summary>
    /// <remarks>
    /// Output that is clearly older is not played, because a transport that was stuck would otherwise go on
    /// with what was said long ago. The engine starts a new session instead, so declare enough.
    /// </remarks>
    TimeSpan MaxLatency { get; }

    /// <summary>
    /// Starts exchanging audio. Called on a pool thread; it should return at once and connect in the
    /// background. A start that takes more than two seconds is given up.
    /// </summary>
    /// <param name="link">The engine's side. Every start gets a new one.</param>
    void Connect(IExternalVoiceLink link);

    /// <summary>
    /// Stops. The link must not be used any more once this returns. A transport that takes more than two
    /// seconds is cut off: its link then refuses everything, so it cannot reach a later session.
    /// </summary>
    void Disconnect();
}
