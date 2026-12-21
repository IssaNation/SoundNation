namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A chord bound to an action, such as playing a sound or muting the microphone.
/// </summary>
public readonly record struct HotkeyBinding
{
    /// <summary>
    /// Creates a binding.
    /// </summary>
    /// <param name="actionId">The stable ID of the action, as stored in settings.</param>
    /// <param name="chord">The chord that triggers the action.</param>
    /// <param name="reserved">
    /// Whether to reserve the chord through Windows, so the app in front never sees it. Only keyboard
    /// chords whose key is not a modifier can ask for it, and Windows reserves only some keys (function,
    /// keypad and media keys); for any other key the request is reported as not supported and the
    /// chord works as a normal, watched hotkey.
    /// </param>
    public HotkeyBinding(string actionId, Chord chord, bool reserved = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        if (chord.IsEmpty)
        {
            throw new ArgumentException("A binding needs a chord.", nameof(chord));
        }

        if (reserved && (chord.IsMouse || ModifierKeyTable.IsModifierKey(chord.Key)))
        {
            throw new ArgumentException("Windows can reserve only keyboard chords whose key is not a modifier.", nameof(reserved));
        }

        ActionId = actionId;
        Chord = chord;
        Reserved = reserved;
    }

    /// <summary>
    /// Gets the stable ID of the action.
    /// </summary>
    public string ActionId { get; }

    /// <summary>
    /// Gets the chord that triggers the action.
    /// </summary>
    public Chord Chord { get; }

    /// <summary>
    /// Gets a value indicating whether the chord is reserved through Windows, so the app in front
    /// never sees it. Without it, SoundNation only watches the keys and the app in front still gets them.
    /// </summary>
    public bool Reserved { get; }
}
