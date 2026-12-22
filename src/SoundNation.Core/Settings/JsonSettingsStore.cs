using SoundNation.Core.Storage;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Settings;

/// <summary>
/// Stores <see cref="AppSettings"/> as a JSON file. Saves write a temporary file next to the
/// target and then replace the target in one rename, so a crash never leaves half a file.
/// </summary>
/// <remarks>
/// A stored document that cannot be read at all is moved aside under a name with the time, never
/// replacing an earlier copy, and the reset settings are saved in its place: the defaults, but with
/// update checks off. The unreadable document may have turned them off, and a broken file must never
/// turn them back on. A single value this build does not know, such as an enum name added by a newer
/// build, does not make the document unreadable; see <see cref="LenientEnumConverter{TEnum}"/>.
/// Every such reset raises <see cref="SettingsReset"/>.
/// </remarks>
public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    /// <summary>
    /// What follows the settings file's name in the name of a copy kept aside because it could not be
    /// read, before the time it was kept: <c>settings.json.unreadable-20261221T120000Z</c>.
    /// </summary>
    public const string UnreadableSuffix = JsonDocumentStore<AppSettings>.UnreadableSuffix;

    private readonly JsonDocumentStore<AppSettings> _store;

    /// <summary>
    /// Creates a store for the given file. The file and its folder are created on the first save.
    /// </summary>
    /// <param name="filePath">The full path of the settings file.</param>
    public JsonSettingsStore(string filePath)
    {
        _store = new(
            filePath,
            SettingsJsonContext.Default.AppSettings,
            new() { CreateDefault = () => new(), CreateReset = () => ResetSettings, Upgrade = Upgrade });
        _store.KeptUnreadable += (_, keptAs) => SettingsReset?.Invoke(this, keptAs);
    }

    /// <summary>
    /// Raised once for every reset: each time a load or update through this store finds the stored
    /// document unreadable, keeps it aside and resets the settings. The argument is the full path
    /// where the document was kept. It is raised on the thread of that load or update, after the
    /// store's lock is released and before the call returns, so a handler may use the store. A
    /// handler must not throw.
    /// </summary>
    public event EventHandler<string>? SettingsReset;

    /// <summary>
    /// Gets the full path of the settings file.
    /// </summary>
    public string FilePath => _store.FilePath;

    /// <summary>
    /// Gets where the stored document was kept the last time it could not be read through this store,
    /// or <see langword="null"/> if that has not happened. When set, the settings were reset: the
    /// defaults, with update checks off.
    /// </summary>
    public string? UnreadableCopyPath => _store.UnreadableCopyPath;

    /// <summary>
    /// Gets the settings used after the stored document could not be read: the defaults, except that
    /// update checks are off.
    /// </summary>
    internal static AppSettings ResetSettings => new() { Updates = new() { Mode = UpdateMode.Off } };

    /// <inheritdoc/>
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        (await _store.LoadAsync(cancellationToken).ConfigureAwait(false)).Document;

    /// <inheritdoc/>
    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        _store.SaveAsync(settings, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>The load, the change and the save happen under one lock, so no other load or save
    /// through this store can come in between.</remarks>
    public Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken cancellationToken = default) =>
        _store.UpdateAsync(change, cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => _store.Dispose();

    private static AppSettings Upgrade(AppSettings? read)
    {
        var settings = read ?? new AppSettings();

        // A hand edit can set a whole section to null; treat that as "not set".
        if (settings.Updates is null)
        {
            settings = settings with { Updates = new() };
        }

        // Version 1 is the first schema, so there is nothing to migrate yet. Migrations from an
        // older version go here, one step per version. A document without a schemaVersion reads as 0,
        // the oldest, so it goes through every step. A newer version is left untouched.
        return settings.SchemaVersion < AppSettings.CurrentSchemaVersion
            ? settings with { SchemaVersion = AppSettings.CurrentSchemaVersion }
            : settings;
    }
}
