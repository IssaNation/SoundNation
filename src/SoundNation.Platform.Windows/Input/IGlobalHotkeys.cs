using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// What the app needs of <see cref="GlobalHotkeys"/>.
/// </summary>
public interface IGlobalHotkeys : IDisposable
{
    /// <summary>
    /// Raised on the hotkey thread when a bound action is pressed or released.
    /// </summary>
    event HotkeyActionHandler? ActionTriggered;

    /// <summary>
    /// Raised on the hotkey thread when another program comes to the front that keeps key presses from this
    /// one, because it runs as administrator. Reserved hotkeys still work there.
    /// </summary>
    event EventHandler<ForegroundProcessInfo>? Blocked;

    /// <summary>
    /// Starts listening.
    /// </summary>
    void Start();

    /// <summary>
    /// Changes the hotkeys.
    /// </summary>
    /// <param name="map">The new hotkeys.</param>
    /// <returns>What became of the bindings that Windows was asked to reserve; empty before the start and during a capture.</returns>
    IReadOnlyList<HotkeyReservation> SetMap(HotkeyMap map);

    /// <summary>
    /// Lets the user press a chord to choose it. No hotkey fires until <see cref="EndCapture"/>.
    /// </summary>
    /// <param name="captured">Called on the hotkey thread with each chord that is pressed.</param>
    void BeginCapture(Action<Chord> captured);

    /// <summary>
    /// Ends a capture and brings the hotkeys back. Does nothing without one.
    /// </summary>
    /// <returns>As for <see cref="SetMap"/>.</returns>
    IReadOnlyList<HotkeyReservation> EndCapture();
}
