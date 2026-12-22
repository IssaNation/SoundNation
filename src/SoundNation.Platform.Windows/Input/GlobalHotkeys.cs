using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// The app's hotkeys: a <see cref="RawInputListener"/> feeding a <see cref="HotkeyMatcher"/>, with the
/// rules that keep them right. Mouse buttons are watched while a mouse chord is bound, and after that
/// until no mouse button is held; held actions are resynced with the real key state whenever a
/// release may have been lost; and reserved bindings are registered with Windows.
/// </summary>
/// <remarks>
/// <see cref="ActionTriggered"/> and the listener's events run on the hotkey thread. All other members
/// may be called from any thread.
/// </remarks>
public sealed class GlobalHotkeys : IGlobalHotkeys
{
    private readonly RawInputListener _listener = new();
    private readonly HotkeyMatcher _matcher = new();
    private readonly IKeyStateSource _keyState;
    private readonly HashSet<Chord> _reserved = [];
    private HotkeyMap _map = HotkeyMap.Empty;
    private IReadOnlyList<HotkeyReservation> _reservations = [];

    // Both belong to the hotkey thread, and are set during a capture.
    private ChordCapture? _capture;
    private Action<Chord>? _captured;

    /// <summary>
    /// Creates the hotkeys, stopped and with an empty map.
    /// </summary>
    public GlobalHotkeys()
        : this(new AsyncKeyStateSource())
    {
    }

    /// <summary>
    /// Creates the hotkeys with another source of the real key state, for tests.
    /// </summary>
    internal GlobalHotkeys(IKeyStateSource keyState)
    {
        _keyState = keyState;
        _listener.InputReceived += OnInput;
        _listener.ForegroundChanged += OnInputMayBeStale;
        _listener.ForegroundChanged += OnForegroundChanged;
        _listener.DevicesChanged += OnInputMayBeStale;
    }

    /// <summary>
    /// Raised on the hotkey thread when a bound action is pressed or released.
    /// </summary>
    public event HotkeyActionHandler? ActionTriggered
    {
        add => _matcher.ActionTriggered += value;
        remove => _matcher.ActionTriggered -= value;
    }

    /// <inheritdoc/>
    public event EventHandler<ForegroundProcessInfo>? Blocked;

    /// <summary>
    /// Gets the listener, for its statistics and its foreground events.
    /// </summary>
    public RawInputListener Listener => _listener;

    /// <inheritdoc/>
    public bool IsBlocked => ForegroundProcess.Query() is { BlocksHotkeys: true };

    /// <summary>
    /// Gets the current hotkeys.
    /// </summary>
    public HotkeyMap Map => Volatile.Read(ref _map);

    /// <summary>
    /// Gets the outcome of reserving each binding that asked for it, as of the last map applied.
    /// </summary>
    public IReadOnlyList<HotkeyReservation> Reservations => Volatile.Read(ref _reservations);

    /// <summary>
    /// Starts watching the keyboard, and the mouse if the map needs it.
    /// </summary>
    public void Start()
    {
        _listener.Start();
        _listener.Invoke(() => Apply(Map));
    }

    /// <summary>
    /// Replaces the hotkeys. Actions already pressed are released by their own key or button as usual:
    /// the mouse stays watched until no mouse button is held. A key or button that is held while the
    /// new map starts binding it, such as the key just picked in a "press a key" box, fires only when
    /// it is next pressed, not on its auto-repeat. That works for mouse buttons and for the keys that
    /// can be reserved (the keypad digits and Decimal only with Num Lock on and Shift up). Any other key shares its virtual key
    /// with another key or changes it with the layout, so its held state cannot be read reliably, and
    /// its next auto-repeat fires once, as a press.
    /// </summary>
    /// <param name="map">The new hotkeys.</param>
    /// <returns>The outcome of reserving each binding that asked for it; empty before <see cref="Start"/>.</returns>
    public IReadOnlyList<HotkeyReservation> SetMap(HotkeyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        Volatile.Write(ref _map, map);
        return _listener.IsRunning ? _listener.Invoke(() => Apply(map)) : [];
    }

    /// <summary>
    /// Releases every held action whose key or button is no longer down. This happens by itself when
    /// the window in front changes, the desktop switches or a device is removed; call it when the app
    /// knows of another moment, for example when its own window is activated.
    /// </summary>
    public void Resync()
    {
        if (_listener.IsRunning)
        {
            _listener.Invoke(() => OnInputMayBeStale(this, EventArgs.Empty));
        }
    }

    /// <summary>
    /// Releases every held action, for example when the user switches hotkeys off. Keys still held
    /// do not press again on their auto-repeat, only when they are next pressed.
    /// </summary>
    public void ReleaseAll()
    {
        if (_listener.IsRunning)
        {
            _listener.Invoke(_matcher.ReleaseAll);
        }
    }

    /// <summary>
    /// Stops watching input and gives back every reserved chord.
    /// </summary>
    public void Dispose() => _listener.Dispose();

    /// <summary>
    /// Gets whether Windows can keep a chord from other programs; see <see cref="RawInputListener.Reserve"/>.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>Whether it can be asked to. Another program may hold the chord already.</returns>
    public static bool CanReserve(Chord chord) => !chord.IsEmpty && !chord.IsMouse && VirtualKeyMap.ToReservableVirtualKey(chord.Key) != 0;

    /// <inheritdoc/>
    public void BeginCapture(Action<Chord> captured)
    {
        ArgumentNullException.ThrowIfNull(captured);
        _listener.Invoke(() =>
        {
            _capture = new();
            _captured = captured;
            _matcher.TracksUnbound = true;
            Apply(Map);
        });
    }

    /// <inheritdoc/>
    public IReadOnlyList<HotkeyReservation> EndCapture() => !_listener.IsRunning
        ? []
        : _listener.Invoke(() =>
        {
            if (_capture is null)
            {
                return Reservations;
            }

            _capture = null;
            _captured = null;
            _matcher.TracksUnbound = false;
            return Apply(Map);
        });

    private void OnInput(in RawInputEvent input)
    {
        // The matcher goes on with an empty map, so that it knows the held keys when the hotkeys come back.
        if (_capture is not null && !input.IsReservedHotkey && _capture.TryComplete(input.Input, out var chord))
        {
            _captured?.Invoke(chord);
        }

        if (input.IsReservedHotkey)
        {
            // Windows matched the chord itself; the modifier state seen through Raw Input may be
            // missing, for example while a window run as administrator is in front.
            _matcher.PressReserved(input.ReservedChord, input.Input.Timestamp);
        }
        else
        {
            _matcher.Process(input.Input);
            if (input.Input.IsMouse && !input.Input.IsDown)
            {
                UpdateMouseListening();
            }
        }
    }

    private void OnForegroundChanged(object? sender, EventArgs e)
    {
        if (Blocked is { } blocked && ForegroundProcess.Query() is { BlocksHotkeys: true } process)
        {
            blocked(this, process);
        }
    }

    private void OnInputMayBeStale(object? sender, EventArgs e)
    {
        if (_capture is not null)
        {
            // It may have missed that a modifier was let go.
            _capture = new();
        }

        _matcher.Resync(_keyState);
        UpdateMouseListening();
    }

    // Runs on the hotkey thread. After the last mouse chord is unbound, the mouse stays watched until
    // no mouse button is held, so the release of a held mouse action still arrives.
    private void UpdateMouseListening()
    {
        var wanted = _matcher.Map.HasMouseChords || _matcher.IsMouseButtonHeld || _capture is not null;
        if (wanted != _listener.ListenToMouse)
        {
            _listener.ListenToMouse = wanted;
        }
    }

    // Runs on the hotkey thread.
    private List<HotkeyReservation> Apply(HotkeyMap map)
    {
        if (_capture is not null)
        {
            map = HotkeyMap.Empty;
        }

        _matcher.SetMap(map, _keyState);
        UpdateMouseListening();

        var wanted = map.Bindings.Where(binding => binding.Reserved).ToList();
        foreach (var chord in _reserved.Where(chord => !wanted.Exists(binding => binding.Chord == chord)).ToList())
        {
            _listener.Unreserve(chord);
            _reserved.Remove(chord);
        }

        var results = new List<HotkeyReservation>(wanted.Count);
        foreach (var binding in wanted)
        {
            var result = _listener.Reserve(binding.Chord);
            if (result == HotkeyReservationResult.Reserved)
            {
                _reserved.Add(binding.Chord);
            }

            results.Add(new HotkeyReservation(binding.ActionId, binding.Chord, result));
        }

        Volatile.Write(ref _reservations, results);
        return results;
    }
}
