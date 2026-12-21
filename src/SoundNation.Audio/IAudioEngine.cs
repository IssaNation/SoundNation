namespace SoundNation.Audio;

/// <summary>
/// The real-time mixer behind SoundNation: it mixes the microphone and the sounds into what
/// others hear (sent to a virtual cable) and what you hear (sent to your headphones).
/// </summary>
/// <remarks>
/// <para>
/// The engine is built as channels with sends: <see cref="EngineChannel.Microphone"/> and
/// <see cref="EngineChannel.Sounds"/> each have a level, a mute and a send to each of the two
/// outputs. Each output runs on its own device clock with its own audio thread and limiter.
/// </para>
/// <para>
/// Every method may be called from any thread, including the UI thread, and none of them blocks
/// on audio. Commands reach the audio threads through lock-free queues; levels are picked up at the
/// next block and ramped so they never click.
/// </para>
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
    /// Gets the level meters. They can be read from the UI at any rate without allocating.
    /// </summary>
    AudioEngineMeters Meters { get; }

    /// <summary>
    /// Opens the devices named in <paramref name="options"/> and starts mixing. Waits first for a
    /// stop that is still closing devices.
    /// </summary>
    /// <param name="options">The devices and buffer size to use.</param>
    /// <param name="cancellationToken">
    /// Cancels the start. Devices already being opened are closed again before the task ends.
    /// </param>
    /// <returns>A task that completes when audio is flowing.</returns>
    /// <exception cref="InvalidOperationException">The engine is already running, or a device is missing or cannot be opened.</exception>
    Task StartAsync(AudioEngineOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops mixing and closes the devices. A start still opening devices is waited for, and what it
    /// opened is closed. Does nothing when the engine is not running.
    /// </summary>
    /// <param name="cancellationToken">
    /// Stops waiting for the devices to close. They are closed all the same, and a later
    /// <see cref="StartAsync"/> waits until they are.
    /// </param>
    /// <returns>A task that completes when the devices are closed.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts playing a sound. Many sounds can play at once; each fades in over a few milliseconds.
    /// </summary>
    /// <param name="clip">The decoded sound.</param>
    /// <param name="outputs">Where to play it: what you hear, what others hear, or both.</param>
    /// <param name="gain">The sound's own linear gain, from 0 to 16 (1 plays it as recorded).</param>
    /// <param name="repeat">Whether to loop the sound until it is stopped.</param>
    /// <returns>The new voice, or <see cref="VoiceId.None"/> when the engine is not running.</returns>
    VoiceId PlaySound(SoundClip clip, AudioOutputs outputs = AudioOutputs.Both, float gain = 1f, bool repeat = false);

    /// <summary>
    /// Fades out one playing sound. Does nothing if it has already finished.
    /// </summary>
    /// <param name="voice">The voice returned by <see cref="PlaySound"/>.</param>
    void StopSound(VoiceId voice);

    /// <summary>
    /// Fades out every playing sound.
    /// </summary>
    void StopAllSounds();

    /// <summary>
    /// Sets a channel's level (its fader), applied to both of its sends.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="level">The linear level, from 0 to 16; 1 is unity.</param>
    void SetChannelLevel(EngineChannel channel, float level);

    /// <summary>
    /// Mutes or unmutes a channel without changing its level.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="muted">Whether the channel is silent.</param>
    void SetChannelMuted(EngineChannel channel, bool muted);

    /// <summary>
    /// Sets how much of a channel goes to one or both outputs.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="outputs">The outputs whose send to set.</param>
    /// <param name="level">The linear send level, from 0 to 16; 1 is unity.</param>
    void SetSendLevel(EngineChannel channel, AudioOutputs outputs, float level);

    /// <summary>
    /// Takes a snapshot of the glitch counters, buffer levels and timings. Allocates nothing.
    /// </summary>
    /// <returns>The statistics; all zero when the engine is not running.</returns>
    AudioEngineStatistics GetStatistics();

    /// <summary>
    /// Starts new minimum and maximum measurements in the statistics, for example for each line of a
    /// periodic log. Counters are not reset.
    /// </summary>
    void ResetMinMaxStatistics();
}
