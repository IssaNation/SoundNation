namespace SoundNation.Platform.Windows.Startup;

/// <summary>
/// The two places in the registry of the current user where Windows keeps which programs start with it.
/// Tests use a fake.
/// </summary>
public interface IStartupRegistry
{
    /// <summary>
    /// Reads a program's command line.
    /// </summary>
    /// <param name="name">The name of the value.</param>
    /// <returns>The command line, or <see langword="null"/> if there is none.</returns>
    string? ReadCommand(string name);

    /// <summary>
    /// Writes a program's command line, in place of the one that is there.
    /// </summary>
    /// <param name="name">The name of the value.</param>
    /// <param name="command">The command line.</param>
    void WriteCommand(string name, string command);

    /// <summary>
    /// Deletes a program's command line, if there is one.
    /// </summary>
    /// <param name="name">The name of the value.</param>
    void DeleteCommand(string name);

    /// <summary>
    /// Reads what Windows notes when the user turns a program off or on in Task Manager or in Windows' settings.
    /// </summary>
    /// <param name="name">The name of the value.</param>
    /// <returns>The note, or <see langword="null"/> if there is none.</returns>
    byte[]? ReadApproval(string name);
}
