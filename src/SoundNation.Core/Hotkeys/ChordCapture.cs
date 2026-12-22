namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Finds out which chord the user presses, for a "press a key" box. A chord ends with a key or a mouse button
/// other than left and right; a modifier key counts by itself when it is let go and nothing else was pressed.
/// </summary>
/// <remarks>
/// Escape without a modifier is left out because it ends the box, and so is the Windows key by itself because
/// it opens the Start menu. Not thread-safe.
/// </remarks>
public sealed class ChordCapture
{
    private int _held;

    // The modifier key that would be the chord by itself. None once more than one was pressed.
    private KeyId _alone;

    /// <summary>
    /// Takes an input event.
    /// </summary>
    /// <param name="input">The event.</param>
    /// <param name="chord">The chord, if this event completed one.</param>
    /// <returns>Whether it completed one.</returns>
    public bool TryComplete(in InputEvent input, out Chord chord)
    {
        chord = default;
        var bit = input.IsMouse ? 0 : ModifierKeyTable.BitOf(input.Key);
        if (bit != 0)
        {
            return TryCompleteModifier(input, bit, out chord);
        }

        if (!input.IsDown)
        {
            return false;
        }

        _alone = KeyId.None;
        var modifiers = ModifierKeyTable.ToModifiers(_held);
        if (input.IsMouse)
        {
            if (input.MouseButton is HotkeyMouseButton.Left or HotkeyMouseButton.Right)
            {
                return false;
            }

            chord = Chord.ForMouseButton(input.MouseButton, modifiers);
            return true;
        }

        if (modifiers == HotkeyModifiers.None && input.Key == ChordRiskRules.Escape)
        {
            return false;
        }

        chord = Chord.ForKey(input.Key, modifiers);
        return true;
    }

    private bool TryCompleteModifier(in InputEvent input, int bit, out Chord chord)
    {
        chord = default;
        if (input.IsDown)
        {
            if ((_held & bit) == 0)
            {
                // AltGr arrives as the left Ctrl key and then the right Alt key, and means the latter.
                var isAltGr = _alone == ModifierKeyTable.LeftCtrl && input.Key == ModifierKeyTable.RightAlt;
                _alone = _held == 0 || isAltGr ? input.Key : KeyId.None;
                _held |= bit;
            }

            return false;
        }

        // A modifier that was held before the box was opened does not count.
        if ((_held & bit) == 0)
        {
            return false;
        }

        _held &= ~bit;
        var key = _alone;
        if (key.IsNone || key == ModifierKeyTable.LeftWin || key == ModifierKeyTable.RightWin)
        {
            return false;
        }

        _alone = KeyId.None;
        chord = Chord.ForKey(key);
        return true;
    }
}
