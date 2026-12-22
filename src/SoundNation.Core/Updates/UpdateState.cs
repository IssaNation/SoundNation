namespace SoundNation.Core.Updates;

/// <summary>
/// What the updater is doing and what it has found: one immutable picture of it, for the window to show.
/// </summary>
public sealed record UpdateState
{
    /// <summary>
    /// Gets how the last check of this run went, or that one is running.
    /// </summary>
    public UpdateProgress Check { get; init; }

    /// <summary>
    /// Gets when the last check was attempted, in this run or an earlier one, or <see langword="null"/> if never.
    /// </summary>
    public DateTimeOffset? LastCheckUtc { get; init; }

    /// <summary>
    /// Gets the release the last check found that is not downloaded yet, or <see langword="null"/>.
    /// </summary>
    public AvailableUpdate? Available { get; init; }

    /// <summary>
    /// Gets how the download of <see cref="Available"/> goes. It is never <see cref="UpdateProgress.Done"/>:
    /// a downloaded release is <see cref="Ready"/>.
    /// </summary>
    public UpdateProgress Download { get; init; }

    /// <summary>
    /// Gets how much of the download is done, from 0 to 100.
    /// </summary>
    public int DownloadPercent { get; init; }

    /// <summary>
    /// Gets the downloaded release that is installed when the program quits, or <see langword="null"/>.
    /// </summary>
    public AvailableUpdate? Ready { get; init; }
}
