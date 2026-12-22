using System.Diagnostics;
using System.Numerics;
using System.Runtime.ExceptionServices;

namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Turns key and mouse button events into action presses and releases, using a <see cref="HotkeyMap"/>.
/// </summary>
/// <remarks>
/// <para>
/// An action is pressed when its key or button goes down with its modifiers held, and released when
/// that key or button goes up. Modifiers matter only at the press: letting go of Ctrl while still
/// holding the key keeps the action pressed. Auto-repeat does not press again, the left and right
/// modifier keys count the same, and the order in which modifiers went down does not matter.
/// </para>
/// <para>
/// Privacy: the matcher keeps no history. It remembers only which modifier keys are held and which
/// bound keys and buttons are held; any other key is dropped at the first check, before anything is
/// stored. It asks the real key state only about keys it tracks or that a new map binds.
/// </para>
/// <para>
/// A key release can be lost, for example when the key goes up on the secure desktop or in a window
/// that Windows does not let SoundNation watch. <see cref="Resync"/> asks the real key state and
/// releases whatever is no longer held. It never presses anything: actions start only from real input.
/// </para>
/// <para>
/// Not thread-safe: call every member from one thread, normally the hotkey thread. Event handlers run
/// synchronously on that thread and must not call back into the matcher.
/// </para>
/// </remarks>
public sealed class HotkeyMatcher
{
    private const int InitialPressCapacity = 8;

    // The mouse button slots come right after the 512 key slots, so they all sit in this word.
    private const int MouseTriggerWord = KeyId.SlotCount / 64;

    // One bit per trigger slot: the bound, non-modifier keys and the buttons that are held.
    private readonly ulong[] _heldTriggers = new ulong[(Chord.TriggerSlotCount + 63) / 64];

    // One bit per modifier key, in ModifierKeyTable order.
    private int _heldModifierKeys;

    // The pressed actions, in press order, and the slot of the key or button holding each one.
    private int[] _pressedSlots = new int[InitialPressCapacity];
    private HotkeyBinding[] _pressedBindings = new HotkeyBinding[InitialPressCapacity];
    private int _pressedCount;

    private HotkeyMap _map = HotkeyMap.Empty;

    /// <summary>
    /// Raised when an action is pressed or released, on the thread that called the matcher.
    /// </summary>
    public event HotkeyActionHandler? ActionTriggered;

    /// <summary>
    /// Gets the hotkeys. <see cref="SetMap"/> changes them.
    /// </summary>
    public HotkeyMap Map => _map;

    /// <summary>
    /// Gets the number of actions currently pressed.
    /// </summary>
    public int PressedCount => _pressedCount;

    /// <summary>
    /// Gets a value indicating whether a mouse button is tracked as held, so its release is still to come.
    /// </summary>
    public bool IsMouseButtonHeld => _heldTriggers[MouseTriggerWord] != 0;

    /// <summary>
    /// Gets the number of keys and buttons the matcher is tracking as held, for tests of the privacy rule.
    /// </summary>
    internal int TrackedInputCount
    {
        get
        {
            var count = BitOperations.PopCount((uint)_heldModifierKeys);
            foreach (var word in _heldTriggers)
            {
                count += BitOperations.PopCount(word);
            }

            return count;
        }
    }

    /// <summary>
    /// Replaces the hotkeys. The change applies to the next press; actions already pressed are
    /// released by their own key as usual, even when the new map no longer binds them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key that the old map did not bind was not tracked, so if it is held while the new map starts
    /// binding it, its next auto-repeat would look like a press. To prevent that, each key and button
    /// the new map binds is checked against the real state, and one that is down counts as held
    /// without pressing anything: it fires when it is next pressed. Only the keys and buttons the new
    /// map binds are asked about, and only those not already tracked.
    /// </para>
    /// <para>
    /// Keys are checked with <see cref="IKeyStateSource.IsKeyDownUnambiguously"/>. The state of some
    /// keys cannot be told apart from another key's: on Windows, Numpad Enter reads the same as Enter,
    /// and Numpad 8 as Up. Counting such a key as held while only the other key is down would lose its
    /// next real press, so it is not counted as held. The cost: if such a key is itself held while the
    /// map changes, its next auto-repeat fires once, as a press. On Windows, that is every key that
    /// cannot be reserved, such as letters, digits and the arrow keys, and the keypad digits and
    /// Decimal while Num Lock is off or Shift is held.
    /// </para>
    /// </remarks>
    /// <param name="map">The new hotkeys.</param>
    /// <param name="source">The real key state.</param>
    public void SetMap(HotkeyMap map, IKeyStateSource source)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(source);
        _map = map;

        foreach (var slot in map.TriggerSlots)
        {
            // Modifier keys are tracked whether bound or not.
            var word = slot >> 6;
            var mask = 1UL << (slot & 63);
            if ((_heldTriggers[word] & mask) == 0
                && (slot >= KeyId.SlotCount || !ModifierKeyTable.IsModifierKey(KeyId.FromSlot(slot)))
                && IsDownUnambiguously(source, slot))
            {
                _heldTriggers[word] |= mask;
            }
        }
    }

    /// <summary>
    /// Processes one input event. Allocation-free.
    /// </summary>
    /// <param name="input">The event.</param>
    public void Process(in InputEvent input)
    {
        var slot = input.TriggerSlot;
        var modifierBit = input.IsMouse ? 0 : ModifierKeyTable.BitOf(input.Key);
        if (modifierBit == 0)
        {
            ProcessTrigger(slot, input.IsDown, input.Timestamp);
            return;
        }

        if (input.IsDown)
        {
            if ((_heldModifierKeys & modifierBit) != 0)
            {
                return;
            }

            // A modifier key can also be the trigger of a chord, such as "RightCtrl".
            // Its own press does not count as a held modifier.
            var held = ModifierKeyTable.ToModifiers(_heldModifierKeys);
            _heldModifierKeys |= modifierBit;
            Press(slot, held, input.Timestamp);
        }
        else if ((_heldModifierKeys & modifierBit) != 0)
        {
            _heldModifierKeys &= ~modifierBit;
            Release(slot, input.Timestamp);
        }
    }

    /// <summary>
    /// Presses the action of a chord that Windows reserved and reported with its hotkey message, which
    /// stands in for the key press that Windows swallowed. Windows has already checked the modifiers and
    /// reports each physical press once, so the modifiers seen so far do not matter and the press is
    /// never taken for a repeat. Windows can keep key events from SoundNation while it still reports
    /// reserved chords, for example while a window run as administrator is in front; when the key is
    /// still tracked as held, its release was lost, and the action is released first. The release of
    /// the key arrives through <see cref="Process"/> as usual. Allocation-free.
    /// </summary>
    /// <param name="chord">The reserved chord, exactly as Windows matched it.</param>
    /// <param name="timestamp">When the press arrived, in <see cref="Stopwatch"/> ticks.</param>
    public void PressReserved(Chord chord, long timestamp)
    {
        // Modifier keys cannot be reserved. A chord missing from the map was unbound after Windows
        // reported it.
        if (ModifierKeyTable.IsModifierKey(chord.Key) || !_map.TryGetBinding(chord, out var binding))
        {
            return;
        }

        var slot = chord.TriggerSlot;
        var word = slot >> 6;
        var mask = 1UL << (slot & 63);
        if ((_heldTriggers[word] & mask) != 0)
        {
            _heldTriggers[word] &= ~mask;
            Release(slot, timestamp);
        }

        _heldTriggers[word] |= mask;
        PressBinding(slot, binding, timestamp);
    }

    /// <summary>
    /// Gets or sets a value indicating whether keys that nothing is bound to are tracked too, for the time the
    /// user chooses a hotkey. The chosen key is still held when it is bound, and its auto-repeat must not press it.
    /// </summary>
    public bool TracksUnbound { get; set; }

    /// <summary>
    /// Releases every pressed action, for example when hotkeys are switched off. Keys and buttons
    /// still held stay tracked as held, so their auto-repeat does not press again and the modifiers
    /// still count; a key presses again once it has been let go and pressed. When an event handler
    /// throws, the other actions are still released, and the first exception is thrown afterwards.
    /// </summary>
    public void ReleaseAll()
    {
        var now = Stopwatch.GetTimestamp();
        ExceptionDispatchInfo? failure = null;
        while (_pressedCount > 0)
        {
            try
            {
                Release(_pressedSlots[0], now);
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
        }

        failure?.Throw();
    }

    /// <summary>
    /// Asks the real key state about every key and button the matcher thinks is held, and releases
    /// those that are not. Call it when a release may have been lost: when the foreground window
    /// changes, when a device is removed, or when the session is unlocked. No timeout is involved:
    /// a key that is still held stays pressed however long it is held.
    /// </summary>
    /// <param name="source">The real key state.</param>
    public void Resync(IKeyStateSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var now = Stopwatch.GetTimestamp();

        var modifierKeys = ModifierKeyTable.Keys;
        for (var index = 0; index < ModifierKeyTable.Count; index++)
        {
            var bit = 1 << index;
            if ((_heldModifierKeys & bit) != 0 && !source.IsKeyDown(modifierKeys[index]))
            {
                _heldModifierKeys &= ~bit;
                Release(modifierKeys[index].Slot, now);
            }
        }

        for (var word = 0; word < _heldTriggers.Length; word++)
        {
            var bits = _heldTriggers[word];
            while (bits != 0)
            {
                var slot = (word * 64) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                if (!IsDown(source, slot))
                {
                    _heldTriggers[word] &= ~(1UL << (slot & 63));
                    Release(slot, now);
                }
            }
        }
    }

    private static bool IsDown(IKeyStateSource source, int slot) =>
        slot >= KeyId.SlotCount
            ? source.IsMouseButtonDown((HotkeyMouseButton)(slot - KeyId.SlotCount))
            : source.IsKeyDown(KeyId.FromSlot(slot));

    private static bool IsDownUnambiguously(IKeyStateSource source, int slot) =>
        slot >= KeyId.SlotCount
            ? source.IsMouseButtonDown((HotkeyMouseButton)(slot - KeyId.SlotCount))
            : source.IsKeyDownUnambiguously(KeyId.FromSlot(slot));

    private void ProcessTrigger(int slot, bool isDown, long timestamp)
    {
        var word = slot >> 6;
        var mask = 1UL << (slot & 63);
        var isHeld = (_heldTriggers[word] & mask) != 0;
        if (isDown)
        {
            // A held key repeating, or a key that nothing is bound to: nothing to do or store.
            if (isHeld || (!_map.IsTrigger(slot) && !TracksUnbound))
            {
                return;
            }

            _heldTriggers[word] |= mask;
            Press(slot, ModifierKeyTable.ToModifiers(_heldModifierKeys), timestamp);
        }
        else if (isHeld)
        {
            _heldTriggers[word] &= ~mask;
            Release(slot, timestamp);
        }
    }

    private void Press(int slot, HotkeyModifiers held, long timestamp)
    {
        if (_map.TryMatch(slot, held, out var binding))
        {
            PressBinding(slot, binding, timestamp);
        }
    }

    private void PressBinding(int slot, HotkeyBinding binding, long timestamp)
    {
        if (_pressedCount == _pressedSlots.Length)
        {
            // Only reached with more than eight actions held at once.
            Array.Resize(ref _pressedSlots, _pressedCount * 2);
            Array.Resize(ref _pressedBindings, _pressedCount * 2);
        }

        _pressedSlots[_pressedCount] = slot;
        _pressedBindings[_pressedCount] = binding;
        _pressedCount++;
        ActionTriggered?.Invoke(new HotkeyActionEvent(binding, isPressed: true, timestamp));
    }

    private void Release(int slot, long timestamp)
    {
        var index = Array.IndexOf(_pressedSlots, slot, 0, _pressedCount);
        if (index < 0)
        {
            return;
        }

        var binding = _pressedBindings[index];
        _pressedCount--;
        Array.Copy(_pressedSlots, index + 1, _pressedSlots, index, _pressedCount - index);
        Array.Copy(_pressedBindings, index + 1, _pressedBindings, index, _pressedCount - index);
        _pressedBindings[_pressedCount] = default;
        ActionTriggered?.Invoke(new HotkeyActionEvent(binding, isPressed: false, timestamp));
    }
}
