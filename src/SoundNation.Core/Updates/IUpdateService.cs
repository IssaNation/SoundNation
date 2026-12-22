namespace SoundNation.Core.Updates;

/// <summary>
/// Finds, downloads and installs updates. The implementation talks to the installer framework;
/// <see cref="UpdateCoordinator"/> decides when to call it.
/// </summary>
/// <remarks>
/// Installing never restarts the program by itself: an update is applied after the program has
/// exited, either when the user quits or, if the program ended without quitting, at the next start
/// before any window opens.
/// </remarks>
public interface IUpdateService
{
    /// <summary>
    /// Gets the running version, for example "0.2.0".
    /// </summary>
    string CurrentVersion { get; }

    /// <summary>
    /// Gets or sets the channel that <see cref="CheckAsync"/> looks in.
    /// </summary>
    UpdateChannel Channel { get; set; }

    /// <summary>
    /// Gets a short description of where updates come from, for logs, for example a repository URL.
    /// </summary>
    string SourceDescription { get; }

    /// <summary>
    /// Gets the update that has been downloaded and is waiting to be installed, or <see langword="null"/>.
    /// </summary>
    AvailableUpdate? PendingUpdate { get; }

    /// <summary>
    /// Asks the update source for a release to replace the running version.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The release, or <see langword="null"/> when the running version is the one to keep.</returns>
    Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Downloads a release found by the last <see cref="CheckAsync"/> and makes it the
    /// <see cref="PendingUpdate"/>.
    /// </summary>
    /// <param name="update">The release to download.</param>
    /// <param name="progress">Receives the progress in percent, from 0 to 100; may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the download; a partial download is discarded.</param>
    /// <returns>A task that completes when the release is ready to install.</returns>
    Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the package of the <see cref="PendingUpdate"/>, so that it is not installed, also not at a later start.
    /// </summary>
    void DiscardPending();

    /// <summary>
    /// Starts the installer, which waits for this process to exit, installs the
    /// <see cref="PendingUpdate"/> silently and does not start the program. Call it as the program exits.
    /// </summary>
    /// <returns><see langword="true"/> when the installer was started.</returns>
    bool ApplyOnExit();

    /// <summary>
    /// Like <see cref="ApplyOnExit"/>, but the installer starts the program again once it is done.
    /// Only for the next-start path, before any window has opened, so the user sees one start.
    /// </summary>
    /// <param name="arguments">The command-line arguments to start the program with.</param>
    /// <returns><see langword="true"/> when the installer was started.</returns>
    bool ApplyOnExitThenStart(IReadOnlyList<string> arguments);
}
