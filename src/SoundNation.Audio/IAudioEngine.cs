using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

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
/// Each device opens, closes and recovers on its own. A device that is missing, in use or unplugged is
/// never an exception: it shows in its <see cref="EndpointStatus"/>, the others go on, and the engine
/// opens it as soon as it can. It never uses another device in its place.
/// </para>
/// <para>
/// Every method may be called from any thread, including the UI thread, and none of them blocks
/// on audio. Levels are picked up at the next block and ramped so they never click. Channel levels,
/// mutes and sends belong to the engine, not to a run: they can be set before it starts and survive every
/// reopened device. All events are raised one at a time and in order on a pool thread.
/// </para>
/// </remarks>
public interface IAudioEngine : IAsyncDisposable
{
    /// <summary>
    /// Raised when a device's status changes.
    /// </summary>
    event EventHandler<EndpointStatus>? EndpointStatusChanged;

    /// <summary>
    /// Raised when a sound has ended, and when a voice changer stalls or recovers.
    /// </summary>
    event EventHandler<EngineEvent>? EventRaised;

    /// <summary>
    /// Gets a value indicating whether the engine is running. It can run without any device.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Gets the number of audio glitches since the engine started, so problems can be shown rather than
    /// guessed. See <see cref="AudioEngineStatistics.GlitchCount"/> for what counts.
    /// </summary>
    long GlitchCount { get; }

    /// <summary>
    /// Gets the level meters. They can be read from the UI at any rate without allocating.
    /// </summary>
    AudioEngineMeters Meters { get; }

    /// <summary>
    /// Gets the number of sounds that are playing, paused or fading out.
    /// </summary>
    int ActiveVoiceCount { get; }

    /// <summary>
    /// Starts the engine and opens the devices in <paramref name="configuration"/>. Waits first for a
    /// stop that is still closing devices.
    /// </summary>
    /// <param name="configuration">The devices and buffer sizes to use.</param>
    /// <param name="cancellationToken">
    /// Cancels the start. Devices already opened are closed again before the task ends.
    /// </param>
    /// <returns>
    /// A task that completes when every device either runs or has reported why not. That takes well under
    /// a second, or up to ten when a driver hangs; the other devices are in use long before.
    /// </returns>
    /// <exception cref="InvalidOperationException">The engine is already running.</exception>
    /// <exception cref="ArgumentException">The configuration is invalid.</exception>
    Task StartAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops mixing and closes the devices. Does nothing when the engine is not running.
    /// </summary>
    /// <param name="cancellationToken">
    /// Stops waiting for the devices to close. They are closed all the same, and a later
    /// <see cref="StartAsync"/> waits until they are.
    /// </param>
    /// <returns>A task that completes when the devices are closed.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the configuration of the running engine. Only devices whose settings changed are reopened.
    /// A <see cref="SetVoiceSource"/> made after this call wins over the configuration's voice source, also
    /// when the configuration is still waiting for its turn: what was turned off stays off.
    /// </summary>
    /// <param name="configuration">The new configuration.</param>
    /// <param name="cancellationToken">Stops waiting; the change is made all the same.</param>
    /// <returns>A task that completes when every device has settled, as for <see cref="StartAsync"/>.</returns>
    /// <exception cref="InvalidOperationException">The engine is not running.</exception>
    /// <exception cref="ArgumentException">The configuration is invalid.</exception>
    Task ConfigureAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes one device of the running engine, or tries the same one again.
    /// </summary>
    /// <param name="role">Which device.</param>
    /// <param name="selection">The new device, or none.</param>
    /// <param name="cancellationToken">Stops waiting; the change is made all the same.</param>
    /// <returns>
    /// The device's status once it has settled, or what it is at the time when a later change took its place.
    /// </returns>
    /// <exception cref="InvalidOperationException">The engine is not running.</exception>
    Task<EndpointStatus> SelectEndpointAsync(EndpointRole role, EndpointSelection selection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tries a device that is not running again now, instead of at its next turn.
    /// </summary>
    /// <param name="role">Which device.</param>
    void RetryEndpoint(EndpointRole role);

    /// <summary>
    /// Gets the state of one device.
    /// </summary>
    /// <param name="role">Which device.</param>
    /// <returns>Its status now.</returns>
    EndpointStatus GetEndpointStatus(EndpointRole role);

    /// <summary>
    /// Changes what feeds the voice bus. Nothing said before the change is heard after it.
    /// </summary>
    /// <param name="source">The new source. <see cref="VoiceSource.None"/> closes the microphone.</param>
    /// <exception cref="InvalidOperationException">The engine is not running.</exception>
    void SetVoiceSource(VoiceSource source);

    /// <summary>
    /// Sets the voice changer that <see cref="VoiceSource.External"/> uses. The engine starts it only
    /// while it runs with that source. The one before it is not heard any more once this returns.
    /// </summary>
    /// <remarks>
    /// None of the transport's code runs on the caller's thread. One whose declared chunk size or latency cannot
    /// work is not started: the voice bus is then <see cref="VoiceBusState.ExternalMissing"/>, and
    /// <see cref="VoiceBusStatistics.HealthDetail"/> says why.
    /// </remarks>
    /// <param name="transport">The connection to the voice changer, or <see langword="null"/> for none.</param>
    void SetExternalVoiceTransport(IExternalVoiceTransport? transport);

    /// <summary>
    /// Drops all voice audio on its way to the outputs and begins again, for example when the voice
    /// changer switches to another voice.
    /// </summary>
    void ResetVoiceBus();

    /// <summary>
    /// Starts playing a sound on every output that is running and that it is sent to. 32 sounds can play
    /// at once; one more fades out the oldest. Each fades in over a few milliseconds.
    /// </summary>
    /// <param name="clip">The decoded sound.</param>
    /// <param name="options">How to play it, or <see langword="null"/> for <see cref="PlayOptions.Default"/>.</param>
    /// <returns>The new voice and where it plays, or why it was refused.</returns>
    PlayResult PlaySound(SoundClip clip, PlayOptions? options = null);

    /// <summary>
    /// Fades out one sound. Does nothing if it has already ended.
    /// </summary>
    /// <param name="voice">The voice returned by <see cref="PlaySound"/>.</param>
    /// <param name="fadeOut">The length of the fade, from 1 millisecond to 2 seconds; 10 ms by default.</param>
    void StopSound(VoiceId voice, TimeSpan? fadeOut = null);

    /// <summary>
    /// Fades out every sound.
    /// </summary>
    /// <param name="fadeOut">The length of the fade, from 1 millisecond to 2 seconds; 10 ms by default.</param>
    void StopAllSounds(TimeSpan? fadeOut = null);

    /// <summary>
    /// Pauses a sound with a short fade. It keeps its position, and counts as one of the 32.
    /// </summary>
    /// <param name="voice">The voice.</param>
    void PauseSound(VoiceId voice);

    /// <summary>
    /// Goes on with a paused sound.
    /// </summary>
    /// <param name="voice">The voice.</param>
    void ResumeSound(VoiceId voice);

    /// <summary>
    /// Plays a sound from its beginning again, also when it is paused. It stays the same voice.
    /// </summary>
    /// <param name="voice">The voice.</param>
    void RestartSound(VoiceId voice);

    /// <summary>
    /// Changes a sound's own gain while it plays.
    /// </summary>
    /// <param name="voice">The voice.</param>
    /// <param name="gain">The new <see cref="PlayOptions.Gain"/>, from 0 to 16.</param>
    void SetSoundGain(VoiceId voice, float gain);

    /// <summary>
    /// Lists the sounds that are playing, paused or fading out. Allocates nothing.
    /// </summary>
    /// <param name="destination">Receives the sounds; 48 is always enough.</param>
    /// <returns>The number of sounds written.</returns>
    int GetVoices(Span<VoiceInfo> destination);

    /// <summary>
    /// Sets a channel's level (its fader), applied to both of its sends. For the microphone, zero counts as
    /// muted: nothing said before the level comes up again is heard after it.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="level">The linear level, from 0 to 16; 1 is unity.</param>
    void SetChannelLevel(EngineChannel channel, float level);

    /// <summary>
    /// Mutes or unmutes a channel without changing its level. Muting the microphone keeps the device
    /// open; nothing said before an unmute is heard after it.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="muted">Whether the channel is silent.</param>
    void SetChannelMuted(EngineChannel channel, bool muted);

    /// <summary>
    /// Sets how much of a channel goes to one or both outputs. Nothing said while the microphone's send to
    /// one of them was zero reaches that output after it comes up again.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="outputs">The outputs whose send to set.</param>
    /// <param name="level">The linear send level, from 0 to 16; 1 is unity.</param>
    void SetSendLevel(EngineChannel channel, AudioOutputs outputs, float level);

    /// <summary>
    /// Sets a channel's level, mute and both sends at once: no audio is ever mixed with only a part of them.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="mix">The values, within the limits of the methods that set one of them.</param>
    void SetChannel(EngineChannel channel, ChannelMix mix);

    /// <summary>
    /// Sets the effects on the user's voice. They belong to the engine, not to a run, as the levels do. A value that changes glides;
    /// turning noise suppression or all effects on or off interrupts the voice for about a tenth of a second.
    /// </summary>
    /// <param name="effects">The values. The default leaves the voice as it is.</param>
    void SetVoiceEffects(VoiceEffects effects);

    /// <summary>
    /// Takes a snapshot of the glitch counters, buffer levels and timings. Allocates nothing.
    /// </summary>
    /// <returns>The statistics since the start. They can still be read after a stop.</returns>
    AudioEngineStatistics GetStatistics();

    /// <summary>
    /// Starts new minimum and maximum measurements in the statistics, for example for each line of a
    /// periodic log. Counters are not reset.
    /// </summary>
    void ResetMinMaxStatistics();

    /// <summary>
    /// Sets every counter in the statistics back to zero, and starts new minimum and maximum measurements.
    /// </summary>
    void ResetStatistics();
}
