using SoundNation.Audio.Mixing;
using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio;

/// <summary>
/// The audio engine on WASAPI shared mode through NAudio: two outputs, each on its own device clock,
/// audio thread and limiter, with the microphone passed through drift-corrected queues.
/// </summary>
/// <remarks>
/// It opens exactly the devices named in <see cref="AudioEngineOptions"/> and never falls back to a
/// default device, never changes a device's volume, and never changes Windows' default devices.
/// The real-time rules its audio threads follow are in the project README.
/// </remarks>
public sealed class AudioEngine : IAudioEngine
{
    /// <summary>The highest accepted linear gain, level or send: 16, which is +24 dB.</summary>
    public const float MaxGain = 16f;

    // Serializes the control side: starting, stopping and sending commands. The audio threads never
    // take it; to them this side is a single producer.
    private readonly Lock _gate = new();
    private readonly MixerParameters _parameters = new();
    private EngineSession? _session;
    private bool _transitioning;
    private bool _disposed;
    private long _lastVoiceId;

    /// <inheritdoc/>
    public bool IsRunning => Volatile.Read(ref _session) is not null;

    /// <inheritdoc/>
    public long GlitchCount => GetStatistics().GlitchCount;

    /// <inheritdoc/>
    public AudioEngineMeters Meters { get; } = new();

    /// <inheritdoc/>
    public async Task StartAsync(AudioEngineOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_session is not null || _transitioning)
            {
                throw new InvalidOperationException("The audio engine is already running.");
            }

            _transitioning = true;
        }

        try
        {
            // Opening devices makes blocking COM calls; keep them off the caller's (UI) thread.
            var session = await Task.Run(() => EngineSession.Open(options, _parameters, Meters), cancellationToken)
                .ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                session.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            lock (_gate)
            {
                if (!_disposed)
                {
                    Volatile.Write(ref _session, session);
                    return;
                }
            }

            // Disposed while the devices were opening.
            session.Dispose();
            throw new ObjectDisposedException(nameof(AudioEngine));
        }
        finally
        {
            lock (_gate)
            {
                _transitioning = false;
            }
        }
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        EngineSession? session;
        lock (_gate)
        {
            session = _session;
            Volatile.Write(ref _session, null);
        }

        if (session is null)
        {
            return;
        }

        // Closing joins the audio threads. If the caller stops waiting, closing still finishes.
        await Task.Run(session.Dispose, CancellationToken.None).WaitAsync(cancellationToken).ConfigureAwait(false);
        Meters.Clear();
    }

    /// <inheritdoc/>
    public VoiceId PlaySound(SoundClip clip, AudioOutputs outputs = AudioOutputs.Both, float gain = 1f, bool repeat = false)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ValidateOutputs(outputs);
        ValidateGain(gain);
        if (outputs == AudioOutputs.None)
        {
            return VoiceId.None;
        }

        lock (_gate)
        {
            if (_session is not { } session)
            {
                return VoiceId.None;
            }

            var voice = new VoiceId(++_lastVoiceId);
            session.Send(new EngineCommand(EngineCommandKind.Play, voice, clip, gain, repeat), outputs);
            return voice;
        }
    }

    /// <inheritdoc/>
    public void StopSound(VoiceId voice)
    {
        if (voice.IsNone)
        {
            return;
        }

        lock (_gate)
        {
            _session?.Send(new EngineCommand(EngineCommandKind.Stop, voice), AudioOutputs.Both);
        }
    }

    /// <inheritdoc/>
    public void StopAllSounds()
    {
        lock (_gate)
        {
            _session?.Send(new EngineCommand(EngineCommandKind.StopAll, VoiceId.None), AudioOutputs.Both);
        }
    }

    /// <inheritdoc/>
    public void SetChannelLevel(EngineChannel channel, float level)
    {
        ValidateChannel(channel);
        ValidateGain(level);
        _parameters.SetLevel(channel, level);
    }

    /// <inheritdoc/>
    public void SetChannelMuted(EngineChannel channel, bool muted)
    {
        ValidateChannel(channel);
        _parameters.SetMuted(channel, muted);
    }

    /// <inheritdoc/>
    public void SetSendLevel(EngineChannel channel, AudioOutputs outputs, float level)
    {
        ValidateChannel(channel);
        ValidateOutputs(outputs);
        ValidateGain(level);
        _parameters.SetSend(channel, outputs, level);
    }

    /// <inheritdoc/>
    public AudioEngineStatistics GetStatistics() => Volatile.Read(ref _session)?.GetStatistics() ?? default;

    /// <inheritdoc/>
    public void ResetMinMaxStatistics() => Volatile.Read(ref _session)?.ResetWindows();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        await StopAsync().ConfigureAwait(false);
    }

    private static void ValidateGain(float gain, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(gain))] string? name = null)
    {
        if (!(gain is >= 0f and <= MaxGain))
        {
            throw new ArgumentOutOfRangeException(name, gain, $"Must be between 0 and {MaxGain}.");
        }
    }

    private static void ValidateOutputs(AudioOutputs outputs)
    {
        if ((outputs & ~AudioOutputs.Both) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outputs), outputs, "Unknown output.");
        }
    }

    private static void ValidateChannel(EngineChannel channel)
    {
        if (channel is not (EngineChannel.Microphone or EngineChannel.Sounds))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown channel.");
        }
    }
}
