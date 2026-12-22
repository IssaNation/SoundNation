using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

/// <summary>
/// Hotkeys without a keyboard: a test presses them.
/// </summary>
internal sealed class FakeGlobalHotkeys : IGlobalHotkeys
{
    private readonly Dictionary<Chord, HotkeyBinding> _pressed = [];
    private Action<Chord>? _captured;

    public event HotkeyActionHandler? ActionTriggered;

    public event EventHandler<ForegroundProcessInfo>? Blocked;

    /// <summary>Gets the hotkeys the app has set.</summary>
    public HotkeyMap Map { get; private set; } = HotkeyMap.Empty;

    public bool IsStarted { get; private set; }

    public bool IsDisposed { get; private set; }

    /// <summary>Gets or sets a value indicating whether the program in front runs as administrator.</summary>
    public bool IsBlocked { get; set; }

    public bool IsCapturing => _captured is not null;

    /// <summary>Gets the chords that another program has reserved.</summary>
    public HashSet<Chord> HeldElsewhere { get; } = [];

    /// <summary>Gets or sets what <see cref="Start"/> fails with.</summary>
    public Exception? FailWith { get; set; }

    public void Start()
    {
        if (FailWith is { } failure)
        {
            throw failure;
        }

        Assert.False(IsStarted, "The hotkeys can be started only once.");
        IsStarted = true;
    }

    public IReadOnlyList<HotkeyReservation> SetMap(HotkeyMap map)
    {
        Map = map;
        return IsCapturing || !IsStarted ? [] : Reserve();
    }

    public void BeginCapture(Action<Chord> captured)
    {
        Assert.True(IsStarted);
        _captured = captured;
    }

    public IReadOnlyList<HotkeyReservation> EndCapture()
    {
        _captured = null;
        return Reserve();
    }

    public void Dispose() => IsDisposed = true;

    /// <summary>
    /// Presses a chord, such as "Ctrl+Numpad1". Without a capture, the hotkey it belongs to goes off.
    /// </summary>
    public void Press(string chord)
    {
        if (_captured is not null)
        {
            _captured(Chord.Parse(chord));
        }
        else
        {
            Raise(chord);
        }
    }

    /// <summary>
    /// Lets go of a chord.
    /// </summary>
    public void Release(string chord)
    {
        // As the real ones do: it goes to what was pressed, whatever the chord belongs to by now.
        if (_pressed.Remove(Chord.Parse(chord), out var binding))
        {
            ActionTriggered?.Invoke(new(binding, isPressed: false, timestamp: 0));
        }
    }

    /// <summary>
    /// Brings a program to the front that runs as administrator.
    /// </summary>
    public void Block(string program) => Blocked?.Invoke(this, new(4711, program, ProcessElevation.Elevated));

    private void Raise(string chord)
    {
        if (Map.TryGetActionId(Chord.Parse(chord), out var id) && Map.TryGetBinding(id, out var binding))
        {
            _pressed[binding.Chord] = binding;
            ActionTriggered?.Invoke(new(binding, isPressed: true, timestamp: 0));
        }
    }

    private List<HotkeyReservation> Reserve() =>
    [
        .. Map.Bindings.Where(binding => binding.Reserved).Select(binding => new HotkeyReservation(
            binding.ActionId,
            binding.Chord,
            HeldElsewhere.Contains(binding.Chord) ? HotkeyReservationResult.InUse : HotkeyReservationResult.Reserved)),
    ];
}
