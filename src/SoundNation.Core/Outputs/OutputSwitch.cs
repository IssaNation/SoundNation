namespace SoundNation.Core.Outputs;

/// <summary>
/// What a switch to another output changes.
/// </summary>
/// <param name="Target">The ID of the device to switch to.</param>
/// <param name="ChangesMain">Whether Windows' default has to change.</param>
/// <param name="ChangesCommunications">Whether Windows' device for calls goes with it.</param>
/// <param name="ChangesHearing">Whether SoundNation's "You hear" goes with it.</param>
public sealed record OutputSwitch(string Target, bool ChangesMain, bool ChangesCommunications, bool ChangesHearing)
{
    /// <summary>
    /// Finds what has to change. The device for calls and "You hear" move only if they are on the device that is left:
    /// otherwise the user has chosen them on their own.
    /// </summary>
    /// <remarks>
    /// When a device goes, Windows moves both of its defaults by itself, often to the same device. So what they were before tells whether
    /// they belong together. A separate device for calls is left to Windows also while it is gone: it takes it again when it is back.
    /// </remarks>
    /// <param name="target">The ID of the device to switch to.</param>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <param name="left">What Windows played to until a device came or went, or <see langword="null"/> if none did.</param>
    /// <param name="areCallsAway">Whether calls have a device of their own that is not connected now; see <see cref="OutputWatch"/>.</param>
    public static OutputSwitch Plan(string target, OutputDefaults now, string? hearing, OutputDefaults? left = null, bool areCallsAway = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(now);

        left ??= now;
        var areCallsTogether = !areCallsAway && IsSame(left.Communications, left.Main) && (IsSame(now.Communications, now.Main) || IsSame(now.Communications, left.Main));
        return new(
            target,
            ChangesMain: !IsSame(now.Main, target),
            ChangesCommunications: areCallsTogether && !IsSame(now.Communications, target),
            ChangesHearing: hearing is not null && !IsSame(hearing, target) && (IsSame(hearing, now.Main) || IsSame(hearing, left.Main)));
    }

    /// <summary>
    /// Tells whether Windows did all it was asked to. It changes its three defaults one after another, and can stop between them.
    /// </summary>
    /// <param name="now">What Windows plays to now.</param>
    public bool IsDone(OutputDefaults now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return (!ChangesMain || (IsSame(now.Main, Target) && IsSame(now.Console, Target))) && (!ChangesCommunications || IsSame(now.Communications, Target));
    }

    /// <summary>
    /// Finds the device the hotkey switches to: the next one in the user's order that is connected, or the first one if
    /// the present device is not in the order.
    /// </summary>
    /// <param name="order">The IDs in the user's order.</param>
    /// <param name="connected">The IDs of the devices that can be switched to now.</param>
    /// <param name="current">The ID of Windows' default device, or <see langword="null"/> for none.</param>
    /// <returns>Its ID, or <see langword="null"/> if there is no other one.</returns>
    public static string? FindNext(IReadOnlyList<string> order, IReadOnlyCollection<string> connected, string? current)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(connected);

        var start = IndexOf(order, current) + 1;
        return Enumerable.Range(0, order.Count)
            .Select(step => order[(start + step) % order.Count])
            .FirstOrDefault(id => !IsSame(id, current) && Contains(connected, id));
    }

    /// <summary>
    /// Tells whether two IDs mean the same device. Windows does not always write an ID in the same case.
    /// </summary>
    public static bool IsSame(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    internal static bool Contains(IEnumerable<string> ids, string id) => ids.Contains(id, StringComparer.OrdinalIgnoreCase);

    internal static bool AreSame(IEnumerable<string> first, IEnumerable<string> second) =>
        first.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(second);

    internal static int IndexOf(IReadOnlyList<string> order, string? id)
    {
        for (var index = 0; index < order.Count; index++)
        {
            if (IsSame(order[index], id))
            {
                return index;
            }
        }

        return -1;
    }
}
