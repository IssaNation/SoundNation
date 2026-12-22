namespace SoundNation.Platform.Windows.Startup;

/// <summary>
/// What Windows does with this program when the user signs in.
/// </summary>
/// <param name="IsOn">Whether there is an entry that starts this copy of the program.</param>
/// <param name="IsHidden">Whether that entry starts it hidden.</param>
/// <param name="OtherCommand">
/// The command line when the entry starts something else, such as another copy of the program; otherwise
/// <see langword="null"/>.
/// </param>
/// <param name="IsTurnedOffInWindows">
/// Whether the entry is there but Windows does not use it, because the user turned it off in Task Manager or in
/// Windows' settings. Windows does not document how it notes that, so this is a hint; when in doubt it is
/// <see langword="false"/>.
/// </param>
public readonly record struct StartupEntry(bool IsOn, bool IsHidden, string? OtherCommand, bool IsTurnedOffInWindows);
