using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// The names the user's own keyboard layout gives to keys, for showing hotkeys on screen. Settings
/// files use the stable names of <see cref="KeyId.ToString"/> instead.
/// </summary>
public static unsafe class KeyDisplayNames
{
    private const int MaxNameLength = 64;
    private const int ExtendedKeyFlag = 1 << 24;

    /// <summary>
    /// Gets the name of a key in the current thread's keyboard layout, for example "A" for the key
    /// that a settings file calls "Q" on a French keyboard, or <see langword="null"/> when the layout has no name for it.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>The layout's name for the key, or <see langword="null"/>.</returns>
    public static string? GetName(KeyId key)
    {
        if (key.IsNone)
        {
            return null;
        }

        // GetKeyNameText takes a WM_KEYDOWN lParam: the scan code in bits 16-23, the extended flag in bit 24.
        var lParam = (key.ScanCode << 16) | (key.IsExtended ? ExtendedKeyFlag : 0);
        var buffer = stackalloc char[MaxNameLength];
        var length = InputNativeMethods.GetKeyNameText(lParam, buffer, MaxNameLength);
        return length > 0 ? new string(buffer, 0, length) : null;
    }
}
