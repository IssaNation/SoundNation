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

    private readonly Func<AudioEngineOptions, MixerParameters, AudioEngineMeters, IEngineSession> _openSession;

    // Starting, stopping and disposing take turns: each waits for the one before it to finish, so a
    // stop that comes while a start is opening devices closes what that start opened, and a start
    // never overlaps a session that is still closing. The audio threads never take it.
    private readonly SemaphoreSlim _transition = new(1, 1);

    // Serializes publishing the session and sending commands. The audio threads never take it; to
    // them this side is a single producer.
    private readonly Lock _gate = new();
    private readonly MixerParameters _parameters = new();
    private IEngineSession? _session;
    private bool _disposed;
    private long _lastVoiceId;

    /// <summary>Creates an engine. It opens no device until <see cref="StartAsync"/>.</summary>
    public AudioEngine()
        : this(EngineSession.Open)
    {
    }

    /// <summary>Creates an engine that opens its devices with <paramref name="openSession"/>, for tests.</summary>
    internal AudioEngine(Func<AudioEngineOptions, MixerParameters, AudioEngineMeters, IEngineSession> openSession)
    {
        _openSession = openSession;
    }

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
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        await _transition.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
            if (_session is not null)
            {
                throw new InvalidOperationException("The audio engine is already running.");
            }

            // Opening devices makes blocking COM calls; keep them off the caller's (UI) thread. Once
            // opening has begun it runs to the end, so that whatever it opens is closed again here.
            var session = await Task.Run(() => _openSession(options, _parameters, Meters), cancellationToken)
                .ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                await CloseAsync(session).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }

            lock (_gate)
            {
                Volatile.Write(ref _session, session);
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken = default) =>
        // Stopping always runs to the end, so that no device is left open and the meters are cleared;
        // the token only stops the caller waiting for it.
        StopCoreAsync().WaitAsync(cancellationToken);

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

    /// <summary>
    /// Stops the engine for good: waits for a start or stop in progress, then closes the devices.
    /// </summary>
    /// <returns>A task that completes when the devices are closed.</returns>
    public async ValueTask DisposeAsync()
    {
        // From here on nothing new starts; a start already opening devices finishes first, and what
        // it opened is closed below with the rest.
        Volatile.Write(ref _disposed, true);
        await StopCoreAsync().ConfigureAwait(false);
    }

    private async Task StopCoreAsync()
    {
        await _transition.WaitAsync().ConfigureAwait(false);
        try
        {
            IEngineSession? session;
            lock (_gate)
            {
                session = _session;
                Volatile.Write(ref _session, null);
            }

            if (session is not null)
            {
                await CloseAsync(session).ConfigureAwait(false);
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task CloseAsync(IEngineSession session)
    {
        try
        {
            // Closing joins the audio threads; keep it off the caller's thread.
            await Task.Run(session.Dispose, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            // The audio threads have stopped writing to the meters.
            Meters.Clear();
        }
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
