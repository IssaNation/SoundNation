using SoundNation.Core.Settings;

namespace SoundNation.App.Settings;

/// <summary>
/// The settings the app is running with. Each change is saved through the store, one save at a
/// time and in order, so the file always ends up holding the last change.
/// </summary>
/// <remarks>
/// <para>Changes are made on the UI thread. Saving happens in the background.</para>
/// <para>The store is the one <c>Program</c> creates for the settings file, shared with the updater.
/// Each change is applied to the stored document under the store's lock
/// (<see cref="ISettingsStore.UpdateAsync"/>) rather than overwriting it with <see cref="Current"/>,
/// so a value the updater saved in between, such as the time of its last check, is kept.</para>
/// </remarks>
internal sealed class SettingsService
{
    private readonly ISettingsStore _store;
    private Task _lastSave = Task.CompletedTask;

    // Changes whose save failed. The next save applies them again, so the file catches up with what
    // the page shows. Only the save chain touches it, one save at a time.
    private Func<AppSettings, AppSettings>? _unsaved;

    public SettingsService(ISettingsStore store, AppSettings loaded)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loaded);

        _store = store;
        AtStartup = loaded;
        Current = loaded;
    }

    /// <summary>
    /// Raised on the UI thread after <see cref="Current"/> changes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the settings as they were when the app started. Settings that take effect only at
    /// start, such as low-impact mode, are read from here.
    /// </summary>
    public AppSettings AtStartup { get; }

    /// <summary>
    /// Gets the current settings.
    /// </summary>
    public AppSettings Current { get; private set; }

    /// <summary>
    /// Loads the settings and blocks until they are read. Used before the UI starts, because the
    /// rendering mode has to be chosen then. A file that cannot be opened at all (for example one
    /// locked by another program) gives the defaults, so the app still starts.
    /// </summary>
    /// <param name="store">The store on the settings file.</param>
    public static SettingsService Load(ISettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        AppSettings loaded;
        try
        {
            // Called on the main thread before Avalonia exists, so there is no UI context to deadlock on.
            loaded = store.LoadAsync().GetAwaiter().GetResult();
        }
        catch (IOException)
        {
            loaded = new AppSettings();
        }
        catch (UnauthorizedAccessException)
        {
            loaded = new AppSettings();
        }

        return new SettingsService(store, loaded);
    }

    /// <summary>
    /// Applies a change and saves it.
    /// </summary>
    /// <param name="change">Returns the new settings from the given ones, normally with a <see langword="with"/> expression.
    /// It is applied to <see cref="Current"/> at once and to the stored document when saving.</param>
    /// <returns>A task that completes when this change is on disk, and fails if it could not be saved.</returns>
    public Task UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var updated = change(Current);
        if (updated == Current)
        {
            return Task.CompletedTask;
        }

        Current = updated;
        Changed?.Invoke(this, EventArgs.Empty);
        _lastSave = SaveAfterAsync(_lastSave, change);
        return _lastSave;
    }

    /// <summary>
    /// Waits until every change made so far has been saved or has failed.
    /// </summary>
    public Task FlushAsync() => Task.WhenAny(_lastSave);

    private async Task SaveAfterAsync(Task previous, Func<AppSettings, AppSettings> change)
    {
        // Saves run in order. A failed earlier save was already reported to its caller, so only its completion matters here.
        await Task.WhenAny(previous).ConfigureAwait(false);

        var unsaved = _unsaved;
        var changes = unsaved is null ? change : stored => change(unsaved(stored));
        try
        {
            await _store.UpdateAsync(changes).ConfigureAwait(false);
            _unsaved = null;
        }
        catch
        {
            _unsaved = changes;
            throw;
        }
    }
}
