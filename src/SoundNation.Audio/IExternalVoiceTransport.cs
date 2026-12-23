namespace SoundNation.Audio;

/// <summary>
/// Carries microphone audio to a voice changer and the changed voice back. Stage 2 implements it for the
/// helper process.
/// </summary>
/// <remarks>
/// The rules for the audio itself are on <see cref="IExternalVoiceLink"/>. The engine calls everything here on a
/// pool thread, one call after the other, and gives up on a call after two seconds. It reads
/// <see cref="Delay"/> once, before <see cref="Connect"/>, and keeps the value for as long as it uses the transport.
/// </remarks>
public interface IExternalVoiceTransport
{
    /// <summary>
    /// Gets how long after an input block its output block is played, up to one second, in steps of 10 ms: anything in between is
    /// rounded up. All of a session is played
    /// with this delay, so it has to be enough for the longest that an answer takes in normal running, with the wait
    /// for the rest of the piece that the voice changer works on.
    /// </summary>
    /// <remarks>
    /// Output that comes later is not played, because a transport that was stuck would otherwise go on with what was
    /// said long ago. The engine starts a new session instead.
    /// </remarks>
    TimeSpan Delay { get; }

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
