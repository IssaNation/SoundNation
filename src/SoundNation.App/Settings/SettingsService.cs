using SoundNation.Core.Settings;

namespace SoundNation.App.Settings;

/// <summary>
/// The settings the app is running with. Each change is saved through the store, one save at a
/// time and in order, so the file always ends up holding the last change.
/// </summary>
/// <remarks>
/// Changes are made on the UI thread. Saving happens in the background.
/// </remarks>
internal sealed class SettingsService : IDisposable
{
    private readonly ISettingsStore _store;
    private readonly IDisposable? _ownedStore;
    private Task _lastSave = Task.CompletedTask;

    public SettingsService(ISettingsStore store, AppSettings loaded)
        : this(store, loaded, ownedStore: null)
    {
    }

    private SettingsService(ISettingsStore store, AppSettings loaded, IDisposable? ownedStore)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loaded);

        _store = store;
        _ownedStore = ownedStore;
        AtStartup = loaded;
        Current = loaded;
    }

    /// <summary>
    /// Raised on the UI thread after <see cref="Current"/> changes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the settings file in the user's roaming app data folder (docs/architecture.md, "Where user data lives").
    /// </summary>
    public static string DefaultFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundNation", "settings.json");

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
    /// Loads the settings file and blocks until it is read. Used before the UI starts, because the
    /// rendering mode has to be chosen then. A file that cannot be opened at all (for example one
    /// locked by another program) gives the defaults, so the app still starts.
    /// </summary>
    public static SettingsService Load(string filePath)
    {
        var store = new JsonSettingsStore(filePath);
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

        return new SettingsService(store, loaded, ownedStore: store);
    }

    /// <summary>
    /// Applies a change and saves the result.
    /// </summary>
    /// <param name="change">Returns the new settings from the current ones, normally with a <see langword="with"/> expression.</param>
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
        _lastSave = SaveAfterAsync(_lastSave, updated);
        return _lastSave;
    }

    /// <summary>
    /// Waits until every change made so far has been saved or has failed.
    /// </summary>
    public Task FlushAsync() => Task.WhenAny(_lastSave);

    public void Dispose() => _ownedStore?.Dispose();

    private async Task SaveAfterAsync(Task previous, AppSettings settings)
    {
        // Saves run in order. A failed earlier save was already reported to its caller, so only its completion matters here.
        await Task.WhenAny(previous).ConfigureAwait(false);
        await _store.SaveAsync(settings).ConfigureAwait(false);
    }
}
