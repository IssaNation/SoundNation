namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A bound action being pressed or released. Hold-to-play starts a sound on the press and stops it
/// on the release; other play modes use only the press.
/// </summary>
public readonly struct HotkeyActionEvent
{
    /// <summary>
    /// Creates an action event.
    /// </summary>
    /// <param name="binding">The binding that fired.</param>
    /// <param name="isPressed">Whether the action was pressed rather than released.</param>
    /// <param name="timestamp">When the input that caused it arrived, in <see cref="System.Diagnostics.Stopwatch"/> ticks.</param>
    public HotkeyActionEvent(HotkeyBinding binding, bool isPressed, long timestamp)
    {
        Binding = binding;
        IsPressed = isPressed;
        Timestamp = timestamp;
    }

    /// <summary>
    /// Gets the binding that fired.
    /// </summary>
    public HotkeyBinding Binding { get; }

    /// <summary>
    /// Gets the action's ID.
    /// </summary>
    public string ActionId => Binding.ActionId;

    /// <summary>
    /// Gets a value indicating whether the action was pressed. <see langword="false"/> means released:
    /// its key or button went up, or a reset or resync found that it is no longer held.
    /// </summary>
    public bool IsPressed { get; }

    /// <summary>
    /// Gets when the input that caused the event arrived, in <see cref="System.Diagnostics.Stopwatch"/>
    /// ticks. For a release made by a reset or resync, it is the time of that call.
    /// </summary>
    public long Timestamp { get; }
}
