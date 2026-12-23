using Avalonia.Threading;
using SoundNation.Audio;

namespace SoundNation.App.Services;

/// <summary>
/// What moves in the engine at one moment: the sounds that play and the level meters.
/// </summary>
/// <remarks>The voices are only valid during the call that hands them over. Copy what has to last.</remarks>
internal readonly ref struct LiveFrame
{
    /// <summary>Gets the sounds that are playing, paused or fading out. Their tags name them; see <see cref="Playback.TryGetSound"/>.</summary>
    public ReadOnlySpan<VoiceInfo> Voices { get; init; }

    /// <summary>Gets the peak of what the user hears, the microphone included. Linear; 1 is full scale.</summary>
    public float Me { get; init; }

    /// <summary>Gets the peak of what others hear, the microphone included.</summary>
    public float Others { get; init; }

    /// <summary>Gets the peak of the microphone, before its level and mute.</summary>
    public float Microphone { get; init; }

    /// <summary>Gets how loud the voice is where the gate of its effects looks at it; see <see cref="AudioEngineMeters.Gate"/>.</summary>
    public float Gate { get; init; }
}

/// <summary>
/// Takes one frame of <see cref="LivePoll"/>. It must be quick and should not allocate.
/// </summary>
internal delegate void LiveFrameHandler(LiveFrame frame);

/// <summary>
/// The one timer behind everything in the window that moves by itself: progress, meters, now playing.
/// </summary>
/// <remarks>
/// <para>It runs only while the window can be seen, somebody has registered, and something can move: 30
/// times a second while a sound plays, 15 times while only a running device feeds the meters. After
/// that it hands out one last frame, so nothing stays drawn as if it still played, and stops.</para>
/// <para>The engine does not say when a sound starts, so whoever starts or resumes one calls
/// <see cref="Wake"/>. Everything here is called on the UI thread, <see cref="Wake"/> on any.</para>
/// </remarks>
internal sealed class LivePoll : IDisposable
{
    /// <summary>The time between frames while a sound plays.</summary>
    internal static readonly TimeSpan PlayingInterval = TimeSpan.FromSeconds(1.0 / 30);

    /// <summary>The time between frames while only the meters can move.</summary>
    internal static readonly TimeSpan MeterInterval = TimeSpan.FromSeconds(1.0 / 15);

    /// <summary>The most voices the engine ever has: 32 sounds and 16 that fade out.</summary>
    internal const int MaxVoices = 48;

    // How many frames a meter gets to fall to nothing after its device closed.
    private const int LastFrames = 30;

    private readonly IAudioEngine _engine;
    private readonly DispatcherTimer _timer;
    private readonly UiRefresh _wake;
    private readonly List<Registration> _registrations = [];

    private readonly VoiceInfo[] _voices = new VoiceInfo[MaxVoices];
    private int _idleFrames;
    private bool _ticking;
    private bool _disposed;

    public LivePoll(IAudioEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);

        _engine = engine;
        _timer = new(DispatcherPriority.Input) { Interval = MeterInterval };
        _timer.Tick += (_, _) => Tick();
        _wake = new(Tick);
        engine.EndpointStatusChanged += OnEndpointStatusChanged;
        engine.EventRaised += OnEventRaised;
    }

    /// <summary>Raised after <see cref="IsWindowVisible"/> changed, for what has a source of its own.</summary>
    public event EventHandler? WindowVisibleChanged;

    /// <summary>
    /// Gets or sets a value indicating whether the window can be seen: neither hidden nor minimised.
    /// </summary>
    public bool IsWindowVisible
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Tick();
                WindowVisibleChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets a value indicating whether the timer runs.</summary>
    internal bool IsRunning => _timer.IsEnabled;

    /// <summary>Gets the time between frames now.</summary>
    internal TimeSpan Interval => _timer.Interval;

    /// <summary>
    /// Registers for frames: when a page is shown, not when it is made.
    /// </summary>
    /// <param name="handler">Called on the UI thread for each frame, the first one soon.</param>
    /// <returns>Dispose it when the page is left.</returns>
    public IDisposable Register(LiveFrameHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        var registration = new Registration(this, handler);
        _registrations.Add(registration);
        Wake();
        return registration;
    }

    /// <summary>
    /// Looks at the engine again soon, because something may have begun to move. Can be called on any thread.
    /// </summary>
    public void Wake() => _wake.Request();

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _wake.Dispose();
        _engine.EndpointStatusChanged -= OnEndpointStatusChanged;
        _engine.EventRaised -= OnEventRaised;
    }

    /// <summary>
    /// Hands out a frame and decides when the next one comes.
    /// </summary>
    internal void Tick()
    {
        // A handler that causes a frame gets it with the next one.
        if (_ticking)
        {
            return;
        }

        if (_disposed || !IsWindowVisible || _registrations.Count == 0)
        {
            _timer.Stop();
            return;
        }

        var meters = _engine.Meters;
        var frame = new LiveFrame
        {
            Voices = _voices.AsSpan(0, _engine.GetVoices(_voices)),
            Me = meters.Me.Peak,
            Others = meters.Others.Peak,
            Microphone = meters.Microphone.Peak,
            Gate = meters.Gate.Peak,
        };

        _ticking = true;
        try
        {
            // Backwards, because a handler may end its registration.
            for (var i = _registrations.Count - 1; i >= 0; i--)
            {
                if (i < _registrations.Count)
                {
                    _registrations[i].Handler(frame);
                }
            }
        }
        finally
        {
            _ticking = false;
        }

        Schedule(frame);
    }

    private void Schedule(LiveFrame frame)
    {
        var isPlaying = false;
        foreach (var voice in frame.Voices)
        {
            isPlaying |= voice.State != VoicePlayState.Paused;
        }

        if (!isPlaying && !IsAnyDeviceRunning())
        {
            // A device that just closed may take a moment to set its meter to zero.
            var isSilent = frame is { Me: 0, Others: 0, Microphone: 0, Gate: 0 };
            if (isSilent || ++_idleFrames >= LastFrames)
            {
                _idleFrames = 0;
                _timer.Stop();
                return;
            }
        }
        else
        {
            _idleFrames = 0;
        }

        var interval = isPlaying ? PlayingInterval : MeterInterval;
        if (_timer.Interval != interval)
        {
            _timer.Interval = interval;
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private bool IsAnyDeviceRunning() =>
        _engine.GetEndpointStatus(EndpointRole.Me).State == EndpointState.Running
        || _engine.GetEndpointStatus(EndpointRole.Others).State == EndpointState.Running
        || _engine.GetEndpointStatus(EndpointRole.Microphone).State == EndpointState.Running;

    private void OnEndpointStatusChanged(object? sender, EndpointStatus status) => Wake();

    private void OnEventRaised(object? sender, EngineEvent engineEvent) => Wake();

    private sealed class Registration(LivePoll poll, LiveFrameHandler handler) : IDisposable
    {
        public LiveFrameHandler Handler => handler;

        public void Dispose() => poll._registrations.Remove(this);
    }
}
