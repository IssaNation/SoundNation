namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Handles a key or mouse button event from Raw Input. It runs on the hotkey thread and must return
/// quickly. It sees every key, so it must not store or log keys. Subscribers are the hotkey matcher, a
/// "press a key" box while it is open, and the Lab's diagnostic command, which is the one place that
/// prints keys, to its console only.
/// </summary>
/// <param name="input">The event.</param>
public delegate void RawInputHandler(in RawInputEvent input);
