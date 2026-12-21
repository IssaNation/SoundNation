namespace SoundNation.Core.Paths;

/// <summary>
/// How this copy of the program was deployed. The layout decides where user data lives and
/// whether the program can update itself.
/// </summary>
public enum AppLayout
{
    /// <summary>
    /// Not installed and not portable: a build folder, or files copied by hand. Data lives in the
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
    /// The portable zip: a file named <c>portable</c> sits beside the program. All data lives in a
    /// <c>data</c> folder beside the program, and there is no updater.
    /// </summary>
    Portable,
}
