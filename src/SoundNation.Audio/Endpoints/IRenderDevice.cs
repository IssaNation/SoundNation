namespace SoundNation.Audio.Endpoints;

/// <summary>
/// One opened playback device.
/// </summary>
internal interface IRenderDevice : IDisposable
{
    /// <summary>Gets how often the device normally asks for audio.</summary>
    TimeSpan Period { get; }

    /// <summary>Starts asking <paramref name="callback"/> for audio on the device's own thread.</summary>
    void Start(IRenderCallback callback);

    /// <summary>
    /// Gets the frames that have reached the device since the start, or -1 when it does not say. Audio
    /// thread only; allocates nothing.
    /// </summary>
    long GetPlayedFrames();

    /// <summary>Waits, briefly, until what was rendered last has been played.</summary>
    void Drain();
}
