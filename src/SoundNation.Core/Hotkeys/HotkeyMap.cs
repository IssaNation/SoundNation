using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace SoundNation.Core.Hotkeys;

/// <summary>
/// The hotkeys: which chord triggers which action. Each action has at most one chord, and each chord
/// belongs to at most one action. A map is immutable, so the hotkey thread can read it while the UI
/// builds the next one; every change returns a new map.
/// </summary>
/// <remarks>
/// <para>
/// A chord matches when its key or button goes down while at least its modifiers are held. When
/// several chords on the same key match, the one with the most modifiers wins, so "Numpad5" still
/// fires while Shift is held for sprinting in a game, unless "Shift+Numpad5" is bound too. Between
/// chords with the same number of modifiers, the order Ctrl, Alt, Shift, Win decides.
/// </para>
/// <para>
/// Only the keys and buttons bound here produce actions. Everything else is ignored where it arrives.
/// </para>
/// </remarks>
public sealed class HotkeyMap
{
    private readonly HotkeyBinding[] _bindings;
    private readonly Dictionary<string, int> _indexByAction;
    private readonly Dictionary<Chord, int> _indexByChord;

    // Bindings by trigger slot, most specific first; null where nothing is bound.
    private readonly HotkeyBinding[]?[] _triggers;

    // The trigger slots that have bindings, each once.
    private readonly int[] _triggerSlots;

    private HotkeyMap(HotkeyBinding[] bindings)
    {
        _bindings = bindings;
        _indexByAction = new Dictionary<string, int>(bindings.Length, StringComparer.Ordinal);
        _indexByChord = new Dictionary<Chord, int>(bindings.Length);
        _triggers = new HotkeyBinding[]?[Chord.TriggerSlotCount];
        _triggerSlots = [.. bindings.Select(binding => binding.Chord.TriggerSlot).Distinct()];

        for (var index = 0; index < bindings.Length; index++)
        {
            var binding = bindings[index];
            _indexByAction.Add(binding.ActionId, index);
            _indexByChord.Add(binding.Chord, index);
            HasMouseChords |= binding.Chord.IsMouse;
            HasReservedChords |= binding.Reserved;
        }

        foreach (var group in bindings.GroupBy(binding => binding.Chord.TriggerSlot))
        {
            _triggers[group.Key] = [.. group.OrderByDescending(binding => BitOperations.PopCount((uint)binding.Chord.Modifiers))
                .ThenBy(binding => binding.Chord.Modifiers)];
        }
    }

    /// <summary>
    /// Gets the map with no hotkeys.
    /// </summary>
    public static HotkeyMap Empty { get; } = new([]);

    /// <summary>
    /// Gets the number of bindings.
    /// </summary>
    public int Count => _bindings.Length;

    /// <summary>
    /// Gets the bindings in the order they were added.
    /// </summary>
    public IReadOnlyList<HotkeyBinding> Bindings => _bindings;

    /// <summary>
    /// Gets a value indicating whether any chord uses a mouse button. Mouse input is only read while one does.
    /// </summary>
    public bool HasMouseChords { get; }

    /// <summary>
    /// Gets a value indicating whether any binding reserves its chord through Windows.
    /// </summary>
    public bool HasReservedChords { get; }

    /// <summary>
    /// Builds a map from saved bindings. A binding whose chord or action is already taken by an
    /// earlier one is left out and reported, so a hand-edited settings file cannot break loading.
    /// </summary>
    /// <param name="bindings">The bindings, in order.</param>
    /// <param name="conflicts">The bindings that were left out.</param>
    /// <returns>The map.</returns>
    public static HotkeyMap Create(IEnumerable<HotkeyBinding> bindings, out IReadOnlyList<HotkeyConflict> conflicts)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        var accepted = new List<HotkeyBinding>();
        var actions = new HashSet<string>(StringComparer.Ordinal);
        var chords = new Dictionary<Chord, string>();
        var rejected = new List<HotkeyConflict>();
        foreach (var binding in bindings)
        {
            CheckBinding(binding);
            if (chords.TryGetValue(binding.Chord, out var owner))
            {
                rejected.Add(new HotkeyConflict(binding, owner));
            }
            else if (!actions.Add(binding.ActionId))
            {
                rejected.Add(new HotkeyConflict(binding, binding.ActionId));
            }
            else
            {
                chords.Add(binding.Chord, binding.ActionId);
                accepted.Add(binding);
            }
        }

        conflicts = rejected;
        return accepted.Count == 0 ? Empty : new HotkeyMap([.. accepted]);
    }

    /// <summary>
    /// Binds an action to a chord, replacing the action's previous chord. Fails when another action
    /// already uses the chord; unbind that action first to move the chord.
    /// </summary>
    /// <param name="binding">The binding to add.</param>
    /// <param name="result">The new map, or this map when the bind failed.</param>
    /// <param name="conflictingActionId">The action that already uses the chord, when the bind failed.</param>
    /// <returns><see langword="true"/> when the binding was added.</returns>
    public bool TryBind(HotkeyBinding binding, out HotkeyMap result, [NotNullWhen(false)] out string? conflictingActionId)
    {
        CheckBinding(binding);
        conflictingActionId = FindConflict(binding.Chord, binding.ActionId);
        if (conflictingActionId is not null)
        {
            result = this;
            return false;
        }

        HotkeyBinding[] bindings;
        if (_indexByAction.TryGetValue(binding.ActionId, out var index))
        {
            bindings = (HotkeyBinding[])_bindings.Clone();
            bindings[index] = binding;
        }
        else
        {
            bindings = [.. _bindings, binding];
        }

        result = new HotkeyMap(bindings);
        conflictingActionId = null;
        return true;
    }

    /// <summary>
    /// Removes an action's binding.
    /// </summary>
    /// <param name="actionId">The action.</param>
    /// <returns>The new map, or this map when the action was not bound.</returns>
    public HotkeyMap Unbind(string actionId)
    {
        ArgumentNullException.ThrowIfNull(actionId);
        if (!_indexByAction.TryGetValue(actionId, out var index))
        {
            return this;
        }

        return _bindings.Length == 1 ? Empty : new HotkeyMap([.. _bindings[..index], .. _bindings[(index + 1)..]]);
    }

    /// <summary>
    /// Finds the action that already uses a chord.
    /// </summary>
    /// <param name="chord">The chord to look up.</param>
    /// <param name="ignoringActionId">An action whose own binding does not count, normally the one being edited.</param>
    /// <returns>The action that uses the chord, or <see langword="null"/> when it is free.</returns>
    public string? FindConflict(Chord chord, string? ignoringActionId = null)
    {
        if (!_indexByChord.TryGetValue(chord, out var index))
        {
            return null;
        }

        var owner = _bindings[index].ActionId;
        return string.Equals(owner, ignoringActionId, StringComparison.Ordinal) ? null : owner;
    }

    /// <summary>
    /// Gets an action's binding.
    /// </summary>
    /// <param name="actionId">The action.</param>
    /// <param name="binding">The binding, when the action is bound.</param>
    /// <returns><see langword="true"/> when the action is bound.</returns>
    public bool TryGetBinding(string actionId, out HotkeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(actionId);
        if (_indexByAction.TryGetValue(actionId, out var index))
        {
            binding = _bindings[index];
            return true;
        }

        binding = default;
        return false;
    }

    /// <summary>
    /// Gets the action bound to exactly this chord.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <param name="actionId">The action, when the chord is bound.</param>
    /// <returns><see langword="true"/> when the chord is bound.</returns>
    public bool TryGetActionId(Chord chord, [NotNullWhen(true)] out string? actionId)
    {
        actionId = FindConflict(chord);
        return actionId is not null;
    }

    /// <summary>
    /// Gets the trigger slots of the keys and buttons that the chords use, each once.
    /// </summary>
    internal ReadOnlySpan<int> TriggerSlots => _triggerSlots;

    /// <summary>
    /// Gets a value indicating whether any chord uses the key or button in <paramref name="slot"/>.
    /// </summary>
    internal bool IsTrigger(int slot) => _triggers[slot] is not null;

    /// <summary>
    /// Gets the binding of exactly this chord. Allocation-free.
    /// </summary>
    internal bool TryGetBinding(Chord chord, out HotkeyBinding binding)
    {
        if (_indexByChord.TryGetValue(chord, out var index))
        {
            binding = _bindings[index];
            return true;
        }

        binding = default;
        return false;
    }

    /// <summary>
    /// Finds the most specific binding on <paramref name="slot"/> whose modifiers are all held.
    /// Allocation-free.
    /// </summary>
    internal bool TryMatch(int slot, HotkeyModifiers held, out HotkeyBinding binding)
    {
        var candidates = _triggers[slot];
        if (candidates is not null)
        {
            foreach (var candidate in candidates)
            {
                if ((candidate.Chord.Modifiers & ~held) == 0)
                {
                    binding = candidate;
                    return true;
                }
            }
        }

        binding = default;
        return false;
    }

    private static void CheckBinding(HotkeyBinding binding)
    {
        // default(HotkeyBinding) skips the constructor's checks.
        if (binding.ActionId is null || binding.Chord.IsEmpty)
        {
            throw new ArgumentException("The binding is empty.", nameof(binding));
        }
    }
}
