namespace SoundNation.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/>.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads the settings. Returns defaults when nothing has been saved yet, or when the saved
    /// document cannot be read; an unreadable document is kept aside, not overwritten.
    /// </summary>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The settings.</returns>
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the settings atomically: after a crash or power loss the stored document is either
    /// the previous one or the new one, never a partial write.
    /// </summary>
    /// <param name="settings">The settings to save.</param>
    /// <param name="cancellationToken">Cancels the save; the previous document is then kept.</param>
    /// <returns>A task that completes when the document is on disk.</returns>
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
