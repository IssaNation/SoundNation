namespace SoundNation.Core.Updates;

/// <summary>
/// How far a check or a download is.
/// </summary>
public enum UpdateProgress
{
    /// <summary>
    /// Not started in this run.
    /// </summary>
    None,

    /// <summary>
    /// Running now.
    /// </summary>
    Running,

    /// <summary>
    /// The last one worked.
    /// </summary>
    Done,

    /// <summary>
    /// The last one failed.
    /// </summary>
    Failed,
}
