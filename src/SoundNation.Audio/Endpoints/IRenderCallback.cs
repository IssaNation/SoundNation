namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What a playback device calls, on its own thread.
/// </summary>
internal interface IRenderCallback
{
    /// <summary>Fills the buffer (interleaved stereo at 48 kHz). The real-time rules apply.</summary>
    void Render(Span<float> interleaved);

    /// <summary>Tells that the stream has ended, by itself or because it was closed.</summary>
    /// <param name="exception">Why it ended by itself, or <see langword="null"/>.</param>
    void OnStopped(Exception? exception);
}
