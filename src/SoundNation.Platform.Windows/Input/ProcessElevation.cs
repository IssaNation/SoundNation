namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Whether a process runs as administrator.
/// </summary>
public enum ProcessElevation
{
    /// <summary>
    /// It could not be told, for example for a protected process such as some anti-cheat games.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The process runs with standard rights.
    /// </summary>
    NotElevated,

    /// <summary>
    /// The process runs as administrator. A standard process cannot read an elevated process's
    /// token, so a refused read from a standard process is also reported as elevated.
    /// </summary>
    Elevated,
}
