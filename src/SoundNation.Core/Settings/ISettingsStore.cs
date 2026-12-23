namespace SoundNation.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/>.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads the settings. Returns defaults when nothing has been saved yet. A saved document that
    /// cannot be read is kept aside, not overwritten, and the settings are reset to the
    /// defaults, which allow no update checks.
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

    /// <summary>
    /// Loads the settings, applies <paramref name="change"/> and saves the result. The app saves every
    /// change this way (the Settings page and the updater share one store), so no change can overwrite
    /// another saved in between. <see cref="JsonSettingsStore"/> does the three steps as one; this
    /// default does them one after another, which is enough for stores used by one caller.
    /// </summary>
    /// <param name="change">Returns the new settings, given the stored ones.</param>
    /// <param name="cancellationToken">Cancels the change; the previous document is then kept.</param>
    /// <returns>The settings as saved.</returns>
    async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        var updated = change(await LoadAsync(cancellationToken).ConfigureAwait(false));
        await SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    /// <summary>
    /// Does the same for a caller that knows all settings: if what was saved before is gone, because the document was deleted or could not be
    /// read, one change on top of the defaults would mean little. This default knows of no such case.
    /// </summary>
    /// <param name="change">As for the other method.</param>
    /// <param name="restore">Used in its place then. Returns all settings with the change, given the defaults and what was saved on top of them since.</param>
    /// <param name="cancellationToken">As for the other method.</param>
    /// <returns>The settings as saved.</returns>
    Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, Func<AppSettings, AppSettings> restore, CancellationToken cancellationToken = default) =>
        UpdateAsync(change, cancellationToken);
}
