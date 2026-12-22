namespace SoundNation.Core.Outputs;

/// <summary>
/// A switch that the user's order asks for.
/// </summary>
/// <param name="Target">The ID of the device to switch to.</param>
/// <param name="Left">What Windows played to before. It may have moved away from it already.</param>
public sealed record OutputStep(string Target, OutputDefaults Left);

/// <summary>
/// Decides when to switch by the user's order: when the device in use goes, and when a better one comes. It never does
/// anything a second time, so it does not fight a user or a program that chose something else.
/// </summary>
/// <remarks>
/// It only compares what it is shown. Show it the devices once they have been quiet for a moment: a headset can go and
/// come back while it connects.
/// </remarks>
public sealed class OutputFollower
{
    // Those of the last look. Without one, there is nothing to compare with.
    private IReadOnlyCollection<string>? _connected;
    private OutputDefaults _defaults = new(null, null);

    // Whether that default is only what Windows chose because one of the order went. The user has not asked for it.
    private bool _isForced;

    // What somebody chose in Windows after a device came or went, and before the next look.
    private string? _chosen;

    /// <summary>
    /// Compares the devices with those of the last look. The first look only remembers them.
    /// </summary>
    /// <param name="order">The IDs in the user's order, only of devices that may be switched to.</param>
    /// <param name="connected">The IDs of all connected devices that play.</param>
    /// <param name="defaults">What Windows plays to.</param>
    /// <returns>What to do, or <see langword="null"/> for nothing.</returns>
    public OutputStep? Look(IReadOnlyList<string> order, IReadOnlyCollection<string> connected, OutputDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(connected);
        ArgumentNullException.ThrowIfNull(defaults);

        var (before, last) = (_connected, _defaults);
        var (left, current) = (last.Main, defaults.Main);
        _connected = connected;
        _defaults = defaults;
        var isLost = left is not null && before is not null && !OutputSwitch.Contains(connected, left);
        var wasOurs = _isForced || OutputSwitch.IndexOf(order, left) >= 0;
        var isChosen = _chosen is not null && OutputSwitch.IsSame(_chosen, current);
        _chosen = null;
        _isForced = !isChosen && ((isLost && wasOurs) || (_isForced && (left is null || OutputSwitch.IsSame(current, left))));
        if (before is null)
        {
            return null;
        }

        var target = isLost && wasOurs
            ? order.FirstOrDefault(id => OutputSwitch.Contains(connected, id))
            : FindBetter(order, connected.Where(id => !OutputSwitch.Contains(before, id)), current, left, wasOurs);

        // Not if it is what the order wants too: Windows may have moved there by itself, and "You hear" has to go with it.
        if (isChosen && !OutputSwitch.IsSame(target, current))
        {
            return null;
        }

        return target is null || (OutputSwitch.IsSame(target, current) && OutputSwitch.IsSame(target, left)) ? null : new(target, last);
    }

    /// <summary>
    /// Remembers that SoundNation has just switched. What the user or this order chose is not forced on them.
    /// </summary>
    /// <param name="defaults">What Windows plays to now.</param>
    /// <param name="connected">The IDs of the devices that were connected when the user asked for it: what came or went before counts less
    /// than their wish. <see langword="null"/> if it was this order that asked.</param>
    public void OnSwitched(OutputDefaults defaults, IReadOnlyCollection<string>? connected = null)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        _defaults = defaults;
        _isForced = false;
        _chosen = null;
        if (_connected is not null && connected is not null)
        {
            _connected = connected;
        }
    }

    /// <summary>
    /// Remembers that somebody chose a device in Windows. What came or went before it changes nothing any more.
    /// </summary>
    /// <param name="defaults">What Windows plays to now.</param>
    /// <param name="connected">The IDs of the connected devices.</param>
    public void OnChosen(OutputDefaults defaults, IReadOnlyCollection<string> connected)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(connected);
        if (_connected is null || OutputSwitch.AreSame(_connected, connected))
        {
            // Nothing did, so this is where the next event starts from.
            OnSwitched(defaults);
        }
        else
        {
            _chosen = defaults.Main;
        }
    }

    // Of the devices that came, the one that stands higher in the order than what is used.
    private string? FindBetter(IReadOnlyList<string> order, IEnumerable<string> came, string? current, string? left, bool wasOurs)
    {
        var best = came.Select(id => OutputSwitch.IndexOf(order, id)).Where(index => index >= 0).DefaultIfEmpty(-1).Min();
        if (best < 0)
        {
            return null;
        }

        // Windows often moves to a device that comes by itself. It is still the user's order that asked for it, and
        // "You hear" has to go with it.
        var isThere = OutputSwitch.IsSame(order[best], current) && wasOurs;
        var compared = OutputSwitch.IndexOf(order, isThere ? left : current);
        var isOurs = isThere || compared >= 0 || _isForced;
        return isOurs && (compared < 0 || best < compared) ? order[best] : null;
    }
}
