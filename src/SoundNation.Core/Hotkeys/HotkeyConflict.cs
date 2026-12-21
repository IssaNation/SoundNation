namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A binding that was not added to a <see cref="HotkeyMap"/> because its chord or its action was
/// already bound.
/// </summary>
/// <param name="Binding">The binding that was left out.</param>
/// <param name="ExistingActionId">
/// The action that already uses the chord, or the binding's own action when that action was already bound.
/// </param>
public sealed record HotkeyConflict(HotkeyBinding Binding, string ExistingActionId)
{
    /// <summary>
    /// Gets a value indicating whether the binding's action was listed twice, rather than its chord
    /// being taken by another action.
    /// </summary>
    public bool IsDuplicateAction => string.Equals(Binding.ActionId, ExistingActionId, StringComparison.Ordinal);
}
