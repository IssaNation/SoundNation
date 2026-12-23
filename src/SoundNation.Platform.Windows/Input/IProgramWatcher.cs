using SoundNation.Core.Profiles;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Looks at which programs run and which one is in front. It only looks when it is asked, and changes nothing.
/// </summary>
/// <remarks>A process is opened for a moment and with the least right Windows offers, and no handle is kept.</remarks>
public interface IProgramWatcher
{
    /// <summary>
    /// Raised when another window has come to the front. Windows is only asked to tell it while somebody listens. Listen and stop on the
    /// same thread, which has a message loop: the UI thread. It is raised there.
    /// </summary>
    event EventHandler? ForegroundChanged;

    /// <summary>Finds the program with the window in front.</summary>
    /// <returns>The program, or <see langword="null"/> if there is none, such as on the desktop, or it cannot be read.</returns>
    ProgramInFront? FindInFront();

    /// <summary>Tells whether a process still runs. Windows can give its ID to another program once it has ended.</summary>
    /// <param name="process">The process.</param>
    bool IsRunning(ProgramProcess process);

    /// <summary>Finds a process of one of some programs.</summary>
    /// <param name="fileNames">The file names of the programs, in any case.</param>
    /// <returns>The process, or <see langword="null"/> if none runs.</returns>
    ProgramProcess? FindRunning(IReadOnlyCollection<string> fileNames);

    /// <summary>
    /// Finds the programs with a window that the user could choose for a profile, the likely games first. Neither this program nor the
    /// parts of Windows that show the windows of others are among them. It can take a while, so it is not for the UI thread.
    /// </summary>
    IReadOnlyList<RunningProgram> FindWithWindow();
}

/// <summary>
/// A process and the program it runs.
/// </summary>
/// <param name="Id">The process ID.</param>
/// <param name="Path">The path of the program.</param>
/// <param name="Started">When it was started, in the unit Windows counts in. The next process of the same program can have the same ID.</param>
public sealed record ProgramProcess(uint Id, string Path, long Started);

/// <summary>
/// The program with the window in front.
/// </summary>
/// <param name="Process">The process the window belongs to.</param>
/// <param name="FillsScreen">Whether the window fills a screen, as that of a game does.</param>
public sealed record ProgramInFront(ProgramProcess Process, bool FillsScreen);
