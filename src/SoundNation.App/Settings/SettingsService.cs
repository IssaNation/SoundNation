using Avalonia.Threading;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.App.Settings;

/// <summary>
/// The settings the app is running with. Each change is saved through the store, one save at a
/// time and in order, so the file always ends up holding the last change.
/// </summary>
/// <remarks>
/// <para>Changes are made on the UI thread. Saving happens in the background.</para>
/// <para>The store is the one <c>Program</c> creates for the settings file, shared with the updater.
/// Each change is applied to the stored document under the store's lock
/// (<see cref="ISettingsStore"/>) rather than overwriting it with <see cref="Current"/>,
/// so a value the updater saved in between, such as the time of its last check, is kept. Only if the file is gone or could not be
/// read, all of <see cref="Current"/> is written, with what the updater has saved since.</para>
/// </remarks>
internal sealed class SettingsService
{
    private readonly ISettingsStore _store;

    // Taken to replace _current, which a reset does on any thread.
    private readonly Lock _gate = new();
    private volatile AppSettings _current;
    private volatile AppSettings? _lastSaved;
    private volatile bool _isSaveFailing;
    private Task _lastSave = Task.CompletedTask;

    // Changes whose save failed. The next save applies them again, so the file catches up with what
    // the page shows. Only the save chain touches it, one save at a time.
    private Func<AppSettings, AppSettings>? _unsaved;

    public SettingsService(ISettingsStore store, AppSettings loaded, SettingsLoadProblem loadProblem = SettingsLoadProblem.None)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loaded);

        _store = store;
        AtStartup = loaded;
        LoadProblem = loadProblem;
        _current = loaded;
        if (store is JsonSettingsStore file)
        {
            // The settings file turned out to be unreadable while the app runs. The app goes on with the settings it has, except for the
            // permission to use the network: the file may have held a newer no, so the user is asked again. Raised on the thread that read
            // the file, before anything else can act on the old answer.
            file.SettingsReset += (_, _) => SetUpdateMode(static _ => null);
        }
    }

    /// <summary>
    /// Raised on the UI thread after <see cref="Current"/> changes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised on any thread when a save has ended, one after another, with what went wrong or
    /// <see langword="null"/>. A save that works also holds every change whose save had failed.
    /// </summary>
    public event EventHandler<Exception?>? SaveEnded;

    /// <summary>
    /// Gets the settings as they were when the app started. Settings that take effect only at
    /// start, such as low-impact mode, are read from here.
    /// </summary>
    public AppSettings AtStartup { get; }

    /// <summary>
    /// Gets why these are not the settings the user left, if so.
    /// </summary>
    public SettingsLoadProblem LoadProblem { get; }

    /// <summary>
    /// Gets the current settings. They can be read on any thread.
    /// </summary>
    public AppSettings Current => _current;

    /// <summary>
    /// Gets what the last save that worked wrote, or <see langword="null"/> before the first one. It can be older than
    /// <see cref="Current"/>, while more saves wait. It can be read on any thread.
    /// </summary>
    public AppSettings? LastSaved => _lastSaved;

    /// <summary>
    /// Gets what the file holds as far as this app knows, or <see langword="null"/> while it could not be opened. It can be read on any thread.
    /// </summary>
    public AppSettings? OnDisk => _lastSaved ?? (LoadProblem == SettingsLoadProblem.NotOpened ? null : AtStartup);

    /// <summary>
    /// Gets a value indicating whether a change is still on its way to the file. If none is, <see cref="OnDisk"/> is what the last save left there.
    /// That is <see cref="Current"/>, unless <see cref="IsSaveFailing"/> says otherwise or somebody has put another file there during the run.
    /// </summary>
    public bool IsSaving => !_lastSave.IsCompleted;

    /// <summary>
    /// Gets a value indicating whether the last save failed, so that the file is older than <see cref="Current"/>.
    /// </summary>
    public bool IsSaveFailing => _isSaveFailing;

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
        var problem = SettingsLoadProblem.None;
        try
        {
            // Called on the main thread before Avalonia exists, so there is no UI context to deadlock on.
            loaded = store.LoadAsync().GetAwaiter().GetResult();
            if (store is JsonSettingsStore { UnreadableCopyPath: not null })
            {
                problem = SettingsLoadProblem.Reset;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            loaded = new AppSettings();
            problem = SettingsLoadProblem.NotOpened;
        }

        return new SettingsService(store, loaded, problem);
    }

    /// <summary>
    /// Applies a change and saves it, for a caller that has nothing to do when saving fails: the status
    /// strip tells the user, and the change is saved with the next one.
    /// </summary>
    /// <param name="change">As for <see cref="UpdateAsync"/>.</param>
    public void Save(Func<AppSettings, AppSettings> change) => Task.WhenAny(UpdateAsync(change));

    /// <summary>
    /// Applies a change and saves it.
    /// </summary>
    /// <param name="change">Returns the new settings from the given ones, normally with a <see langword="with"/> expression.
    /// It is applied to <see cref="Current"/> at once and to the stored document when saving.</param>
    /// <returns>A task that completes when this change is on disk, and fails if it could not be saved.</returns>
    public Task UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        AppSettings updated;
        lock (_gate)
        {
            updated = change(_current);
            if (updated == _current)
            {
                return Task.CompletedTask;
            }

            _current = updated;
        }

        // Before the event: whoever changes something more because of this change is saved after it, as it is in Current.
        var save = SaveAfterAsync(_lastSave, change, updated);
        _lastSave = save;
        Changed?.Invoke(this, EventArgs.Empty);
        return save;
    }

    /// <summary>
    /// Tries to save the changes again whose save failed.
    /// </summary>
    public void RetrySave() => SaveAgain(static settings => settings);

    /// <summary>
    /// Saves something that <see cref="Current"/> has already, for a file that does not have it; see <see cref="IsSaving"/>.
    /// </summary>
    /// <param name="change">Returns the new document from the stored one.</param>
    public void SaveAgain(Func<AppSettings, AppSettings> change) => _lastSave = SaveAfterAsync(_lastSave, change, _current);

    /// <summary>
    /// Waits until every change made so far has been saved or has failed.
    /// </summary>
    public Task FlushAsync() => Task.WhenAny(_lastSave);

    private void SetUpdateMode(Func<UpdateMode?, UpdateMode?> change)
    {
        lock (_gate)
        {
            var mode = change(_current.Updates.Mode);
            if (mode == _current.Updates.Mode)
            {
                return;
            }

            _current = _current with { Updates = _current.Updates with { Mode = mode } };
        }

        Dispatcher.UIThread.Post(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    // State is what the app runs with after the change.
    private async Task SaveAfterAsync(Task previous, Func<AppSettings, AppSettings> change, AppSettings state)
    {
        // Saves run in order. A failed earlier save was already reported to its caller, so only its completion matters here.
        await Task.WhenAny(previous).ConfigureAwait(false);

        var unsaved = _unsaved;
        var changes = unsaved is null ? change : stored => change(unsaved(stored));
        try
        {
            // A change means little without what it was made for: a profile that goes off would find none, and leave its volumes. So all is
            // written if the file has lost it. Only the updater knows more than this state.
            var saved = await _store.UpdateAsync(changes, stored => state with { Updates = changes(stored).Updates }).ConfigureAwait(false);
            _lastSaved = saved;
            _unsaved = null;
            _isSaveFailing = false;

            // When this save found the file unreadable, the answer was forgotten; but it may be the
            // answer that was just given, and saved.
            SetUpdateMode(mode => mode ?? saved.Updates.Mode);
            SaveEnded?.Invoke(this, null);
        }
        catch (Exception exception)
        {
            _unsaved = changes;
            _isSaveFailing = true;
            SaveEnded?.Invoke(this, exception);
            throw;
        }
    }
}
