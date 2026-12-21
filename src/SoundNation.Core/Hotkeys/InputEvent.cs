namespace SoundNation.Core.Hotkeys;

/// <summary>
/// One key or mouse button going down or up, as the input layer reports it.
/// </summary>
/// <remarks>
/// <c>ToString</c> is deliberately not overridden: an event written to a log by mistake
/// shows only the type name, never the key.
/// </remarks>
public readonly struct InputEvent
{
    private InputEvent(KeyId key, HotkeyMouseButton mouseButton, bool isDown, ushort virtualKey, long timestamp)
    {
        Key = key;
        MouseButton = mouseButton;
        IsDown = isDown;
        VirtualKey = virtualKey;
        Timestamp = timestamp;
    }

    /// <summary>
    /// Gets the key, or <see cref="KeyId.None"/> for a mouse button event.
    /// </summary>
    public KeyId Key { get; }

    /// <summary>
    /// Gets the mouse button, or <see cref="HotkeyMouseButton.None"/> for a key event.
    /// </summary>
    public HotkeyMouseButton MouseButton { get; }

    /// <summary>
    /// Gets a value indicating whether the key or button went down. A key held down repeats its
    /// down event; repeats are not marked, and the matcher recognizes them itself.
    /// </summary>
    public bool IsDown { get; }

    /// <summary>
    /// Gets the Windows virtual-key code that came with a key event, or 0. It depends on the keyboard
    /// layout and is kept for display only; <see cref="Key"/> identifies the key.
    /// </summary>
    public ushort VirtualKey { get; }

    /// <summary>
    /// Gets when the event arrived, in <see cref="System.Diagnostics.Stopwatch"/> ticks.
    /// </summary>
    public long Timestamp { get; }

    /// <summary>
    /// Gets a value indicating whether this is a mouse button event.
    /// </summary>
    public bool IsMouse => MouseButton != HotkeyMouseButton.None;

    /// <summary>
    /// Gets the index of the event's key or button in per-trigger tables.
    /// </summary>
    internal int TriggerSlot => IsMouse ? KeyId.SlotCount + (int)MouseButton : Key.Slot;

    /// <summary>
    /// Creates a key event.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="isDown">Whether the key went down.</param>
    /// <param name="timestamp">When the event arrived, in <see cref="System.Diagnostics.Stopwatch"/> ticks.</param>
    /// <param name="virtualKey">The virtual-key code that came with the event, for display, or 0.</param>
    /// <returns>The event.</returns>
    public static InputEvent ForKey(KeyId key, bool isDown, long timestamp, ushort virtualKey = 0)
    {
        if (key.IsNone)
        {
            throw new ArgumentException("A key event needs a key.", nameof(key));
        }

        return new InputEvent(key, HotkeyMouseButton.None, isDown, virtualKey, timestamp);
    }

    /// <summary>
    /// Creates a mouse button event.
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="isDown">Whether the button went down.</param>
    /// <param name="timestamp">When the event arrived, in <see cref="System.Diagnostics.Stopwatch"/> ticks.</param>
    /// <returns>The event.</returns>
    public static InputEvent ForMouseButton(HotkeyMouseButton button, bool isDown, long timestamp)
    {
        if (button is < HotkeyMouseButton.Left or > HotkeyMouseButton.X2)
        {
            throw new ArgumentOutOfRangeException(nameof(button), button, "A mouse event needs a button.");
        }

        return new InputEvent(KeyId.None, button, isDown, virtualKey: 0, timestamp);
    }
}
