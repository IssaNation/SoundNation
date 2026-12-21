namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Counters kept by the <see cref="RawInputListener"/>. They count messages only; no key is recorded.
/// </summary>
/// <param name="KeyboardMessages">Keyboard <c>WM_INPUT</c> messages, including those ignored.</param>
/// <param name="IgnoredKeyboardMessages">
/// Keyboard messages that produced no event: key overruns and the fake keys of escape sequences.
/// </param>
/// <param name="MouseMessages">Mouse <c>WM_INPUT</c> messages, mostly movement.</param>
/// <param name="MouseButtonEvents">Mouse button presses and releases found in those messages.</param>
/// <param name="ReservedHotkeyMessages"><c>WM_HOTKEY</c> messages for reserved chords.</param>
/// <param name="HandlerFailures">Exceptions thrown by event handlers, which the listener caught.</param>
public readonly record struct RawInputStatistics(
    long KeyboardMessages,
    long IgnoredKeyboardMessages,
    long MouseMessages,
    long MouseButtonEvents,
    long ReservedHotkeyMessages,
    long HandlerFailures);
