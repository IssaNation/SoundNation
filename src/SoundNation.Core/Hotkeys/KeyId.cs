namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A physical key, identified by its scan code and extended (E0) flag, so the same key keeps the
/// same identity on every keyboard layout. On a French AZERTY layout, the key that types "A" is
/// <see cref="ToString"/> "Q", because it sits where Q is on a US keyboard.
/// </summary>
/// <remarks>
/// Scan codes follow the Windows convention used by <c>WM_KEYDOWN</c> and <c>GetKeyNameText</c>:
/// Num Lock is <c>0x45</c> with the extended flag and Pause is <c>0x45</c> without it, although Raw
/// Input reports them the other way round (see the Windows input layer, which normalizes them).
/// The virtual-key code, which depends on the layout, is not part of the identity; input events carry
/// it separately for display.
/// </remarks>
public readonly struct KeyId : IEquatable<KeyId>
{
    /// <summary>
    /// The number of distinct keys: 256 scan codes, each with and without the extended flag.
    /// </summary>
    internal const int SlotCount = 512;

    private const int ExtendedSlotBit = 0x100;

    /// <summary>
    /// Creates a key from its scan code.
    /// </summary>
    /// <param name="scanCode">The make code without prefix, from 0x01 to 0xFF.</param>
    /// <param name="isExtended">Whether the scan code has the E0 prefix.</param>
    public KeyId(byte scanCode, bool isExtended)
    {
        if (scanCode == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scanCode), scanCode, "Scan code 0 is not a key.");
        }

        ScanCode = scanCode;
        IsExtended = isExtended;
    }

    /// <summary>
    /// Gets the "no key" value, the same as <see langword="default"/>.
    /// </summary>
    public static KeyId None => default;

    /// <summary>
    /// Gets the scan code without prefix, or 0 for <see cref="None"/>.
    /// </summary>
    public byte ScanCode { get; }

    /// <summary>
    /// Gets a value indicating whether the scan code has the E0 prefix, as the right Ctrl and Alt
    /// keys, the arrow keys and Numpad Enter do.
    /// </summary>
    public bool IsExtended { get; }

    /// <summary>
    /// Gets a value indicating whether this is <see cref="None"/>.
    /// </summary>
    public bool IsNone => ScanCode == 0;

    /// <summary>
    /// Gets a value indicating whether this is one of the eight modifier keys: left or right Ctrl,
    /// Shift, Alt or Windows.
    /// </summary>
    public bool IsModifier => ModifierKeyTable.IsModifierKey(this);

    /// <summary>
    /// Gets the scan code with its prefix, as Windows writes it, for example 0xE01D for Right Ctrl.
    /// </summary>
    public int PrefixedScanCode => IsExtended ? 0xE000 | ScanCode : ScanCode;

    /// <summary>
    /// Gets the index of this key in per-key tables, from 0 to <see cref="SlotCount"/> - 1.
    /// </summary>
    internal int Slot => IsExtended ? ExtendedSlotBit | ScanCode : ScanCode;

    /// <summary>
    /// Tests two keys for equality.
    /// </summary>
    public static bool operator ==(KeyId left, KeyId right) => left.Equals(right);

    /// <summary>
    /// Tests two keys for inequality.
    /// </summary>
    public static bool operator !=(KeyId left, KeyId right) => !left.Equals(right);

    /// <summary>
    /// Reads a key name written by <see cref="ToString"/>, for example "F9", "Numpad5" or "Scan0xE05A".
    /// Letters are case-insensitive.
    /// </summary>
    /// <param name="text">The key name.</param>
    /// <param name="key">The key, or <see cref="None"/> when the name is not known.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> names a key.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out KeyId key) => KeyNames.TryParse(text.Trim(), out key);

    /// <summary>
    /// Reads a key name written by <see cref="ToString"/>.
    /// </summary>
    /// <param name="text">The key name.</param>
    /// <returns>The key.</returns>
    /// <exception cref="FormatException"><paramref name="text"/> is not a key name.</exception>
    public static KeyId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out var key) ? key : throw new FormatException($"'{text}' is not a key name.");
    }

    /// <summary>
    /// Creates a key from the slot index used in per-key tables.
    /// </summary>
    internal static KeyId FromSlot(int slot) => new((byte)(slot & 0xFF), (slot & ExtendedSlotBit) != 0);

    /// <inheritdoc/>
    public bool Equals(KeyId other) => ScanCode == other.ScanCode && IsExtended == other.IsExtended;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is KeyId other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Slot;

    /// <summary>
    /// Gets the stable, layout-independent name used in settings files, for example "F9",
    /// "Numpad5" or "LeftCtrl". Letter and punctuation names are those of a US keyboard.
    /// A key without a name is written as its prefixed scan code, for example "Scan0xE05A".
    /// <see cref="None"/> is an empty string.
    /// </summary>
    public override string ToString() => KeyNames.Format(this);
}
