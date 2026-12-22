using SoundNation.Core.Settings;

namespace SoundNation.Audio;

/// <summary>
/// Turns the stored <c>audio</c> settings into what the engine runs with.
/// </summary>
public static class AudioSettingsMapping
{
    /// <summary>
    /// Gets the devices, the source of the voice and the buffer sizes. The result is always valid: a device
    /// that is not set stays off, and a number out of range has become its default.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The configuration for <see cref="IAudioEngine.StartAsync"/> or <see cref="IAudioEngine.ConfigureAsync"/>.</returns>
    public static AudioEngineConfiguration ToEngineConfiguration(this AudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new()
        {
            Me = Select(settings.Me),
            Others = Select(settings.Others),
            Microphone = Select(settings.Microphone),
            VoiceSource = settings.EffectiveVoiceSource switch
            {
                VoiceSourceChoice.Microphone => VoiceSource.Microphone,
                VoiceSourceChoice.External => VoiceSource.External,
                _ => VoiceSource.None,
            },
            AllowMicrophoneFromOthersDevice = settings.AllowedFeedbackPair is { MicrophoneDeviceId: { } microphone, OthersDeviceId: { } others }
                ? new(microphone, others)
                : null,
            BufferDuration = settings.EffectiveBufferDuration,
            MicrophoneQueueDuration = settings.EffectiveMicrophoneQueueDuration,
        };
    }

    /// <summary>
    /// Sets the levels, mutes and sends of both channels. Call it before the engine starts: a new engine's
    /// microphone is not muted, while the settings mute it until the user says otherwise.
    /// </summary>
    /// <param name="engine">The engine.</param>
    /// <param name="settings">The settings.</param>
    public static void SetChannels(this IAudioEngine engine, AudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        SetChannel(engine, EngineChannel.Microphone, settings.MicrophoneMix);
        SetChannel(engine, EngineChannel.Sounds, settings.SoundsMix);
    }

    private static void SetChannel(IAudioEngine engine, EngineChannel channel, ChannelMix mix)
    {
        // Muted before the levels change and unmuted after, so that nothing is heard at a level in between.
        if (mix.Muted)
        {
            engine.SetChannelMuted(channel, true);
        }

        engine.SetChannelLevel(channel, mix.Level);
        engine.SetSendLevel(channel, AudioOutputs.Me, mix.Me);
        engine.SetSendLevel(channel, AudioOutputs.Others, mix.Others);
        if (!mix.Muted)
        {
            engine.SetChannelMuted(channel, false);
        }
    }

    private static EndpointSelection Select(AudioDeviceChoice? choice) => string.IsNullOrWhiteSpace(choice?.DeviceId)
        ? EndpointSelection.None
        : EndpointSelection.Device(choice.DeviceId, choice.Name);
}
