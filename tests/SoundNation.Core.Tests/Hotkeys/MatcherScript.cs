using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

/// <summary>
/// Drives a <see cref="HotkeyMatcher"/> with readable key sequences and records what it fires as
/// "+action" for a press and "-action" for a release.
/// </summary>
internal sealed class MatcherScript
{
    private long _time;

    public MatcherScript(params (string ActionId, string Chord)[] bindings)
    {
        Matcher = new HotkeyMatcher();
        Matcher.SetMap(MapOf(bindings), new ScriptedKeyState());
        Matcher.ActionTriggered += (in HotkeyActionEvent action) =>
        {
            Fired.Add((action.IsPressed ? "+" : "-") + action.ActionId);
            Timestamps.Add(action.Timestamp);
        };
    }

    public HotkeyMatcher Matcher { get; }

    public List<string> Fired { get; } = [];

    public List<long> Timestamps { get; } = [];

    public static HotkeyMap MapOf(params (string ActionId, string Chord)[] bindings)
    {
        var map = HotkeyMap.Create(bindings.Select(binding => new HotkeyBinding(binding.ActionId, Chord.Parse(binding.Chord))), out var conflicts);
        Assert.Empty(conflicts);
        return map;
    }

    /// <summary>
    /// Plays a sequence such as "Ctrl+ F9+ F9- Ctrl-": a trailing "+" is a key down, a trailing "-"
    /// a key up. "Ctrl" is the left Ctrl key; "Mouse4+" is a button.
    /// </summary>
    public MatcherScript Play(string sequence)
    {
        foreach (var step in sequence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var isDown = step[^1] switch
            {
                '+' => true,
                '-' => false,
                _ => throw new ArgumentException($"Step '{step}' must end in + or -."),
            };
            Matcher.Process(Event(step[..^1], isDown));
        }

        return this;
    }

    /// <summary>
    /// Plays the press of a reserved chord, as Windows reports it with its hotkey message.
    /// </summary>
    public MatcherScript PressReserved(string chord)
    {
        _time += 10;
        Matcher.PressReserved(Chord.Parse(chord), _time);
        return this;
    }

    public MatcherScript Clear()
    {
        Fired.Clear();
        Timestamps.Clear();
        return this;
    }

    private InputEvent Event(string name, bool isDown)
    {
        _time += 10;
        if (name.StartsWith("Mouse", StringComparison.Ordinal))
        {
            return InputEvent.ForMouseButton((HotkeyMouseButton)(name[^1] - '0'), isDown, _time);
        }

        var key = name switch
        {
            "Ctrl" => "LeftCtrl",
            "Alt" => "LeftAlt",
            "Shift" => "LeftShift",
            "Win" => "LeftWin",
            _ => name,
        };
        return InputEvent.ForKey(KeyId.Parse(key), isDown, _time);
    }
}
