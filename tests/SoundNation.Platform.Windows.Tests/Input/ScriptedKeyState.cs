using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// A key state for <see cref="Windows.Input.GlobalHotkeys"/> tests that need a mouse button to look
/// held without any real or injected input. Every key is up.
/// </summary>
internal sealed class ScriptedKeyState : IKeyStateSource
{
    private volatile HotkeyMouseButton _heldButton;

    /// <summary>
    /// Gets or sets the one mouse button that is down, or <see cref="HotkeyMouseButton.None"/>.
    /// </summary>
    public HotkeyMouseButton HeldButton
    {
        get => _heldButton;
        set => _heldButton = value;
    }

    public bool IsKeyDown(KeyId key) => false;

    public bool IsKeyDownUnambiguously(KeyId key) => false;

    public bool IsMouseButtonDown(HotkeyMouseButton button) => button == _heldButton;
}
