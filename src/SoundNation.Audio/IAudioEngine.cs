namespace SoundNation.Audio;

/// <summary>
/// The real-time mixer behind SoundNation: it mixes the microphone and the sounds into what
/// others hear (sent to a virtual cable) and what you hear (sent to your headphones).
/// </summary>
/// <remarks>
/// Milestone 0 defines only the engine's lifecycle; the implementation arrives in milestone 1.
/// </remarks>
public interface IAudioEngine : IAsyncDisposable
{
    /// <summary>
    /// Gets a value indicating whether the engine is running.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Gets the number of audio glitches (buffer underruns and overruns) since the engine started,
    /// so problems can be shown rather than guessed.
    /// </summary>
    long GlitchCount { get; }

    /// <summary>
    /// Opens the devices named in <paramref name="options"/> and starts mixing.
    /// </summary>
    /// <param name="options">The devices and buffer size to use.</param>
    /// <param name="cancellationToken">Cancels opening the devices.</param>
    /// <returns>A task that completes when audio is flowing.</returns>
    Task StartAsync(AudioEngineOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops mixing and closes the devices. Does nothing when the engine is not running.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting for the devices to close.</param>
    /// <returns>A task that completes when the devices are closed.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);
}
