using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

/// <summary>
/// A key state source that answers from a list of held keys, and counts the questions.
/// </summary>
internal sealed class ScriptedKeyState : IKeyStateSource
{
    private readonly HashSet<KeyId> _keys = [];
    private readonly HashSet<KeyId> _sharedKeys = [];
    private readonly HashSet<HotkeyMouseButton> _buttons = [];

    public int Queries { get; private set; }

    public ScriptedKeyState Hold(string key)
    {
        _keys.Add(KeyId.Parse(key));
        return this;
    }

    /// <summary>
    /// Makes a key look held only to <see cref="IsKeyDown"/>, the way Numpad 8 looks held on Windows
    /// while the Up arrow is down.
    /// </summary>
    public ScriptedKeyState HoldShared(string key)
    {
        _sharedKeys.Add(KeyId.Parse(key));
        return this;
    }

    public ScriptedKeyState Hold(HotkeyMouseButton button)
    {
        _buttons.Add(button);
        return this;
    }

    public bool IsKeyDown(KeyId key)
    {
        Queries++;
        return _keys.Contains(key) || _sharedKeys.Contains(key);
    }

    public bool IsKeyDownUnambiguously(KeyId key)
    {
        Queries++;
        return _keys.Contains(key);
    }

    public bool IsMouseButtonDown(HotkeyMouseButton button)
    {
        Queries++;
        return _buttons.Contains(button);
    }
}
