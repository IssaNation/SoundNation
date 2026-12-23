namespace SoundNation.Core.Outputs;

/// <summary>
/// Compares each list of the devices with the one before it, to tell what somebody chose in Windows from what Windows did by itself.
/// </summary>
/// <remarks>It knows only what it was shown, and nothing of it is stored.</remarks>
public sealed class OutputWatch
{
    private IReadOnlyCollection<string> _connected = [];
    private OutputDefaults _defaults = new(null, null);

    // The device for calls that is not connected now and was not the main one.
    private string? _callsAway;

    /// <summary>
    /// Gets a value indicating whether calls have a device of their own that is not connected now. Windows gives it back to them when it
    /// comes, unless their device is changed until then.
    /// </summary>
    public bool AreCallsAway => _callsAway is not null;

    /// <summary>Gets a value indicating whether the last look showed that somebody chose another device for calls.</summary>
    public bool AreCallsChosen { get; private set; }

    /// <summary>
    /// Looks at a new list.
    /// </summary>
    /// <param name="connected">The IDs of all connected devices that play.</param>
    /// <param name="defaults">What Windows plays to, among them.</param>
    /// <returns>Whether somebody chose another main device.</returns>
    public bool See(IReadOnlyCollection<string> connected, OutputDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(connected);
        ArgumentNullException.ThrowIfNull(defaults);

        var (before, last) = (_connected, _defaults);

        // While a device goes, Windows can have none for calls for a moment. The one before that is still the user's.
        (_connected, _defaults) = (connected, defaults with { Communications = defaults.Communications ?? last.Communications });
        AreCallsChosen = IsChoice(last.Communications, defaults.Communications);
        if (_callsAway is not null)
        {
            if (OutputSwitch.Contains(connected, _callsAway) || AreCallsChosen)
            {
                _callsAway = null;
            }
        }
        else if (last is { Main: { } main, Communications: { } calls } && !OutputSwitch.IsSame(calls, main) && !OutputSwitch.Contains(connected, calls))
        {
            _callsAway = calls;
        }

        return IsChoice(last.Main, defaults.Main);

        // Windows moves by itself only when a device goes or comes, and then the device it leaves is gone or the list is another one.
        bool IsChoice(string? from, string? to) =>
            from is not null && to is not null && !OutputSwitch.IsSame(from, to) && OutputSwitch.Contains(connected, from) && OutputSwitch.AreSame(before, connected);
    }
}
