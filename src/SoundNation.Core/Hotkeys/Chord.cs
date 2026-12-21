using System.Text;

namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A hotkey: zero or more modifiers plus one key or one mouse button, for example "Ctrl+Alt+F9",
/// "Numpad5" or "Mouse4". Chords without modifiers are allowed, so single keys, numpad keys and side
/// buttons work; <see cref="Risk"/> says when such a chord is likely to fire by accident.
/// </summary>
/// <remarks>
/// <see cref="ToString"/> writes a stable string for settings files and <see cref="TryParse"/> reads it
/// back. The modifiers are always written in the order Ctrl, Alt, Shift, Win.
/// </remarks>
public readonly struct Chord : IEquatable<Chord>
{
    /// <summary>
    /// The number of trigger slots: one per key, then one per mouse button value.
    /// </summary>
    internal const int TriggerSlotCount = KeyId.SlotCount + 6;

    private const HotkeyModifiers AllModifiers = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Win;
    private const string MousePrefix = "Mouse";
    private const char Separator = '+';

    private Chord(HotkeyModifiers modifiers, KeyId key, HotkeyMouseButton mouseButton)
    {
        Modifiers = modifiers;
        Key = key;
        MouseButton = mouseButton;
    }

    /// <summary>
    /// Gets the modifiers that must be held when the key or button goes down.
    /// </summary>
    public HotkeyModifiers Modifiers { get; }

    /// <summary>
    /// Gets the key, or <see cref="KeyId.None"/> for a mouse chord.
    /// </summary>
    public KeyId Key { get; }

    /// <summary>
    /// Gets the mouse button, or <see cref="HotkeyMouseButton.None"/> for a keyboard chord.
    /// </summary>
    public HotkeyMouseButton MouseButton { get; }

    /// <summary>
    /// Gets a value indicating whether this is the empty chord, <see langword="default"/>.
    /// </summary>
    public bool IsEmpty => Key.IsNone && MouseButton == HotkeyMouseButton.None;

    /// <summary>
    /// Gets a value indicating whether the chord ends in a mouse button rather than a key.
    /// </summary>
    public bool IsMouse => MouseButton != HotkeyMouseButton.None;

    /// <summary>
    /// Gets why this chord is likely to fire by accident, or <see cref="ChordRisk.None"/>.
    /// </summary>
    public ChordRisk Risk => ChordRiskRules.Classify(this);

    /// <summary>
    /// Gets a value indicating whether the UI should warn about this chord.
    /// </summary>
    public bool IsRisky => Risk != ChordRisk.None;

    /// <summary>
    /// Gets the index of the chord's key or button in per-trigger tables.
    /// </summary>
    internal int TriggerSlot => IsMouse ? KeyId.SlotCount + (int)MouseButton : Key.Slot;

    /// <summary>
    /// Tests two chords for equality.
    /// </summary>
    public static bool operator ==(Chord left, Chord right) => left.Equals(right);

    /// <summary>
    /// Tests two chords for inequality.
    /// </summary>
    public static bool operator !=(Chord left, Chord right) => !left.Equals(right);

    /// <summary>
    /// Creates a keyboard chord.
    /// </summary>
    /// <param name="key">The key that triggers the chord. It may itself be a modifier key, such as Right Ctrl.</param>
    /// <param name="modifiers">The modifiers that must be held.</param>
    /// <returns>The chord.</returns>
    public static Chord ForKey(KeyId key, HotkeyModifiers modifiers = HotkeyModifiers.None)
    {
        if (key.IsNone)
        {
            throw new ArgumentException("A chord needs a key.", nameof(key));
        }

        CheckModifiers(modifiers);
        return new Chord(modifiers, key, HotkeyMouseButton.None);
    }

    /// <summary>
    /// Creates a mouse chord.
    /// </summary>
    /// <param name="button">The button that triggers the chord. Left and Right need at least one modifier.</param>
    /// <param name="modifiers">The modifiers that must be held.</param>
    /// <returns>The chord.</returns>
    public static Chord ForMouseButton(HotkeyMouseButton button, HotkeyModifiers modifiers = HotkeyModifiers.None)
    {
        if (button is < HotkeyMouseButton.Left or > HotkeyMouseButton.X2)
        {
            throw new ArgumentOutOfRangeException(nameof(button), button, "A chord needs a mouse button.");
        }

        CheckModifiers(modifiers);
        if (IsClickButton(button) && modifiers == HotkeyModifiers.None)
        {
            throw new ArgumentException("The left and right mouse buttons need a modifier, or every click would fire the hotkey.", nameof(button));
        }

        return new Chord(modifiers, KeyId.None, button);
    }

    /// <summary>
    /// Reads a chord written by <see cref="ToString"/>. Names are case-insensitive, spaces around
    /// "+" are ignored, the modifiers may come in any order, and "Control" and "Windows" are accepted
    /// for "Ctrl" and "Win".
    /// </summary>
    /// <param name="text">The chord, for example "Ctrl+Alt+F9".</param>
    /// <param name="chord">The chord, or the empty chord when the text is not valid.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> is a valid chord.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out Chord chord)
    {
        chord = default;
        var modifiers = HotkeyModifiers.None;
        while (true)
        {
            var separator = text.IndexOf(Separator);
            var token = (separator < 0 ? text : text[..separator]).Trim();
            if (token.IsEmpty)
            {
                return false;
            }

            if (separator < 0)
            {
                return TryParseTrigger(token, modifiers, out chord);
            }

            var modifier = ParseModifier(token);
            if (modifier == HotkeyModifiers.None || (modifiers & modifier) != 0)
            {
                return false;
            }

            modifiers |= modifier;
            text = text[(separator + 1)..];
        }
    }

    /// <summary>
    /// Reads a chord written by <see cref="ToString"/>.
    /// </summary>
    /// <param name="text">The chord, for example "Ctrl+Alt+F9".</param>
    /// <returns>The chord.</returns>
    /// <exception cref="FormatException"><paramref name="text"/> is not a valid chord.</exception>
    public static Chord Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out var chord) ? chord : throw new FormatException($"'{text}' is not a valid hotkey.");
    }

    /// <inheritdoc/>
    public bool Equals(Chord other) => Modifiers == other.Modifiers && Key == other.Key && MouseButton == other.MouseButton;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Chord other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (TriggerSlot << 4) | (int)Modifiers;

    /// <summary>
    /// Gets the stable string for settings files, for example "Ctrl+Alt+F9", "Numpad5" or "Mouse4".
    /// The empty chord is an empty string.
    /// </summary>
    public override string ToString()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        AppendModifier(text, HotkeyModifiers.Ctrl, "Ctrl");
        AppendModifier(text, HotkeyModifiers.Alt, "Alt");
        AppendModifier(text, HotkeyModifiers.Shift, "Shift");
        AppendModifier(text, HotkeyModifiers.Win, "Win");
        if (IsMouse)
        {
            text.Append(MousePrefix).Append((int)MouseButton);
        }
        else
        {
            text.Append(Key.ToString());
        }

        return text.ToString();
    }

    private static bool IsClickButton(HotkeyMouseButton button) =>
        button is HotkeyMouseButton.Left or HotkeyMouseButton.Right;

    private static void CheckModifiers(HotkeyModifiers modifiers)
    {
        if ((modifiers & ~AllModifiers) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(modifiers), modifiers, "Unknown modifier.");
        }
    }

    private static HotkeyModifiers ParseModifier(ReadOnlySpan<char> token)
    {
        if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || token.Equals("Control", StringComparison.OrdinalIgnoreCase))
        {
            return HotkeyModifiers.Ctrl;
        }

        if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
        {
            return HotkeyModifiers.Alt;
        }

        if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
        {
            return HotkeyModifiers.Shift;
        }

        return token.Equals("Win", StringComparison.OrdinalIgnoreCase) || token.Equals("Windows", StringComparison.OrdinalIgnoreCase)
            ? HotkeyModifiers.Win
            : HotkeyModifiers.None;
    }

    private static bool TryParseTrigger(ReadOnlySpan<char> token, HotkeyModifiers modifiers, out Chord chord)
    {
        chord = default;
        if (token.Length == MousePrefix.Length + 1
            && token.StartsWith(MousePrefix, StringComparison.OrdinalIgnoreCase)
            && token[^1] is >= '1' and <= '5')
        {
            var button = (HotkeyMouseButton)(token[^1] - '0');
            if (IsClickButton(button) && modifiers == HotkeyModifiers.None)
            {
                return false;
            }

            chord = new Chord(modifiers, KeyId.None, button);
            return true;
        }

        if (!KeyId.TryParse(token, out var key))
        {
            return false;
        }

        chord = new Chord(modifiers, key, HotkeyMouseButton.None);
        return true;
    }

    private void AppendModifier(StringBuilder text, HotkeyModifiers modifier, string name)
    {
        if ((Modifiers & modifier) != 0)
        {
            text.Append(name).Append(Separator);
        }
    }
}
