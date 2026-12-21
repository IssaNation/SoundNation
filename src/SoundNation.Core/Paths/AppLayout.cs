namespace SoundNation.Core.Paths;

/// <summary>
/// How this copy of the program was deployed. The layout decides where user data lives and
/// whether the program can update itself.
/// </summary>
public enum AppLayout
{
    /// <summary>
    /// Not inside an installer layout: a build folder, or files copied by hand. Data lives in the
    /// user's profile folders, and the program cannot update itself.
    /// </summary>
    Unpackaged,

    /// <summary>
    /// Installed by Setup (the updater, <c>Update.exe</c>, sits one folder up). Data lives in the
    /// user's profile folders, never in the install folder, because the uninstaller deletes that
    /// whole folder and every update replaces the program's own folder.
    /// </summary>
    Installed,

    /// <summary>
    /// The portable zip without an updater: a file named <c>portable</c> sits beside the program.
    /// All data lives in a <c>data</c> folder beside the program, and update checks are off.
    /// </summary>
    Portable,

    /// <summary>
    /// The installer's self-updating portable zip (<c>Update.exe</c> and a <c>.portable</c> file one
    /// folder up). All data lives in a <c>data</c> folder in that top folder, which updates leave alone.
    /// </summary>
    SelfUpdatingPortable,
}
