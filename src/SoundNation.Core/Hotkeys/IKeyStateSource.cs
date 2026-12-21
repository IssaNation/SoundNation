namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Tells whether a key or mouse button is physically held right now. The Windows input layer answers
/// from <c>GetAsyncKeyState</c>; tests answer from a script.
/// </summary>
public interface IKeyStateSource
{
    /// <summary>
    /// Gets a value indicating whether <paramref name="key"/> is held. Answer <see langword="false"/>
    /// when the state cannot be read, so a held action is released rather than stuck.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> when the key is held.</returns>
    bool IsKeyDown(KeyId key);

    /// <summary>
    /// Gets a value indicating whether <paramref name="key"/> is held, answering <see langword="true"/>
    /// only when the state read cannot belong to another key. Answer <see langword="false"/> for a key
    /// whose state is read together with another key's, such as Numpad Enter and Enter on Windows, or
    /// depends on the keyboard layout, and when the state cannot be read.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> when the key itself is held.</returns>
    bool IsKeyDownUnambiguously(KeyId key);

    /// <summary>
    /// Gets a value indicating whether <paramref name="button"/> is held. Answer <see langword="false"/>
    /// when the state cannot be read.
    /// </summary>
    /// <param name="button">The mouse button.</param>
    /// <returns><see langword="true"/> when the button is held.</returns>
    bool IsMouseButtonDown(HotkeyMouseButton button);
}
