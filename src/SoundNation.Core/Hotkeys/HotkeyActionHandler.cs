namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Handles a bound action being pressed or released. It runs on the hotkey thread and must return
/// quickly: queue the work, do not do it here.
/// </summary>
/// <param name="action">The action event.</param>
public delegate void HotkeyActionHandler(in HotkeyActionEvent action);
