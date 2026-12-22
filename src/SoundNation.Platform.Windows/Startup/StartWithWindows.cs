namespace SoundNation.Platform.Windows.Startup;

/// <summary>
/// Starts the program when the user signs in to Windows, through the <c>Run</c> key of the current user.
/// </summary>
/// <remarks>
/// The registry is the only truth: nothing about it is stored elsewhere, and nothing is changed there unless the
/// user asks for it. Every member can throw what the registry throws: <see cref="IOException"/>,
/// <see cref="UnauthorizedAccessException"/> or <see cref="System.Security.SecurityException"/>.
/// </remarks>
public sealed class StartWithWindows
{
    /// <summary>
    /// The number of characters from which on Windows does not run a command line.
    /// </summary>
    internal const int CommandLimit = 260;

    private readonly IStartupRegistry _registry;
    private readonly string _name;
    private readonly string _program;
    private readonly string _hiddenSwitch;

    /// <summary>
    /// Creates it for one copy of the program.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="name">The name of the entry: the product name, which Windows shows to the user in some places.</param>
    /// <param name="program">The full path of what to start.</param>
    /// <param name="hiddenSwitch">The argument that starts the program hidden.</param>
    public StartWithWindows(IStartupRegistry registry, string name, string program, string hiddenSwitch)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentException.ThrowIfNullOrWhiteSpace(hiddenSwitch);

        _registry = registry;
        _name = name;
        _program = program;
        _hiddenSwitch = hiddenSwitch;
    }

    /// <summary>
    /// Gets a value indicating whether the path of the program is so long that Windows would not start it. It is
    /// measured with the switch for a hidden start, so that this switch can always be added.
    /// </summary>
    public bool IsPathTooLong => CommandFor(hidden: true).Length >= CommandLimit;

    /// <summary>
    /// Reads what Windows does now.
    /// </summary>
    /// <returns>The entry.</returns>
    public StartupEntry Read()
    {
        if (_registry.ReadCommand(_name) is not { } command || string.IsNullOrWhiteSpace(command))
        {
            return default;
        }

        var (program, arguments) = Split(command);
        if (!string.Equals(program, _program, StringComparison.OrdinalIgnoreCase))
        {
            return new(IsOn: false, IsHidden: false, command, IsTurnedOffInWindows: false);
        }

        var isHidden = arguments.Split(' ').Contains(_hiddenSwitch, StringComparer.OrdinalIgnoreCase);
        return new(IsOn: true, isHidden, OtherCommand: null, IsTurnedOff(_registry.ReadApproval(_name)));
    }

    /// <summary>
    /// Makes Windows start this copy. An entry that starts another copy becomes this one's.
    /// </summary>
    /// <param name="hidden">Whether to start it hidden.</param>
    /// <exception cref="InvalidOperationException"><see cref="IsPathTooLong"/>.</exception>
    public void TurnOn(bool hidden)
    {
        if (IsPathTooLong)
        {
            throw new InvalidOperationException("The path of the program is too long for Windows to start it.");
        }

        _registry.WriteCommand(_name, CommandFor(hidden));
    }

    /// <summary>
    /// Deletes the entry, unless it starts another copy.
    /// </summary>
    public void TurnOff()
    {
        if (Read().IsOn)
        {
            _registry.DeleteCommand(_name);
        }
    }

    /// <summary>
    /// Deletes the entry when it is exactly what <see cref="TurnOn"/> writes. For uninstalling, where nobody can be
    /// asked about an entry that somebody changed.
    /// </summary>
    public void RemoveOwn()
    {
        var command = _registry.ReadCommand(_name);
        if (command == CommandFor(hidden: false) || command == CommandFor(hidden: true))
        {
            _registry.DeleteCommand(_name);
        }
    }

    private static (string Program, string Arguments) Split(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end < 0 ? (command[1..], "") : (command[1..end], command[(end + 1)..]);
        }

        // Without quotes, as somebody may have written it by hand, a path can still have spaces.
        const string Extension = ".exe";
        var extension = command.IndexOf(Extension + " ", StringComparison.OrdinalIgnoreCase);
        return extension < 0 ? (command, "") : (command[..(extension + Extension.Length)], command[(extension + Extension.Length)..]);
    }

    // Twelve bytes: a number, then the time it was turned off. Seen so far: 2 for on and 3 for off.
    private static bool IsTurnedOff(byte[]? approval) => approval is [3, _, _, _, _, _, _, _, _, _, _, _];

    private string CommandFor(bool hidden) => hidden ? $"\"{_program}\" {_hiddenSwitch}" : $"\"{_program}\"";
}
