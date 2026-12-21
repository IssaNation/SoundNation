using System.Globalization;
using System.Text.Json;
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
/// </remarks>
public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    /// <summary>
    /// What follows the settings file's name in the name of a copy kept aside because it could not be
    /// read, before the time it was kept: <c>settings.json.unreadable-20261221T120000Z</c>.
    /// </summary>
    public const string UnreadableSuffix = ".unreadable";

    private const string TempSuffix = ".tmp";

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string? _unreadableCopyPath;

    /// <summary>
    /// Creates a store for the given file. The file and its folder are created on the first save.
    /// </summary>
    /// <param name="filePath">The full path of the settings file.</param>
    public JsonSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    /// <summary>
    /// Gets the full path of the settings file.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Gets where the stored document was kept the last time it could not be read through this store,
    /// or <see langword="null"/> if that has not happened. When set, the settings were reset: the
    /// defaults, with update checks off.
    /// </summary>
    public string? UnreadableCopyPath => _unreadableCopyPath;

    /// <summary>
    /// Gets the settings used after the stored document could not be read: the defaults, except that
    /// update checks are off.
    /// </summary>
    internal static AppSettings ResetSettings => new() { Updates = new() { Mode = UpdateMode.Off } };

    /// <inheritdoc/>
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadUnderGateAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveUnderGateAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    /// <remarks>The load, the change and the save happen under one lock, so no other load or save
    /// through this store can come in between.</remarks>
    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var updated = change(await LoadUnderGateAsync(cancellationToken).ConfigureAwait(false));
            await SaveUnderGateAsync(updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _gate.Dispose();

    private static AppSettings Upgrade(AppSettings settings)
    {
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

    private async Task<AppSettings> LoadUnderGateAsync(CancellationToken cancellationToken)
    {
        AppSettings? settings;
        try
        {
            settings = await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return NothingSaved();
        }
        catch (DirectoryNotFoundException)
        {
            return NothingSaved();
        }
        catch (JsonException)
        {
            return await ResetUnderGateAsync().ConfigureAwait(false);
        }

        return Upgrade(settings ?? new AppSettings());
    }

    // The defaults, unless this store reset an unreadable document and could not save the reset:
    // update checks then stay off for the rest of the run.
    private AppSettings NothingSaved() => _unreadableCopyPath is null ? new AppSettings() : ResetSettings;

    private async Task<AppSettings> ResetUnderGateAsync()
    {
        // Keep the user's file for inspection or recovery. A copy kept earlier is never replaced.
        _unreadableCopyPath = KeepUnreadableDocument();

        // Saved at once, and not cancelled once the file has moved, so the next start also has update
        // checks off even if nothing else is saved before then.
        var reset = ResetSettings;
        try
        {
            await SaveUnderGateAsync(reset, CancellationToken.None).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // This run still uses the reset settings; see NothingSaved.
        }
        catch (UnauthorizedAccessException)
        {
            // This run still uses the reset settings; see NothingSaved.
        }

        return reset;
    }

    private string KeepUnreadableDocument()
    {
        var keptAt = DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var baseName = $"{_filePath}{UnreadableSuffix}-{keptAt}";
        for (var attempt = 1; ; attempt++)
        {
            // Two documents kept in the same second get -2, -3 and so on.
            var copyPath = attempt == 1 ? baseName : $"{baseName}-{attempt}";
            if (File.Exists(copyPath))
            {
                continue;
            }

            try
            {
                File.Move(_filePath, copyPath, overwrite: false);
                return copyPath;
            }
            catch (IOException) when (File.Exists(copyPath))
            {
                // Another process took the name in between; try the next one.
            }
        }
    }

    private async Task SaveUnderGateAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var tempPath = $"{_filePath}.{Guid.NewGuid():N}{TempSuffix}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);

            var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, settings, SettingsJsonContext.Default.AppSettings, cancellationToken).ConfigureAwait(false);
                // The rename below must not reach the disk before the data does.
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            // Only left behind when the write or the rename failed.
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private async Task<AppSettings?> ReadAsync(CancellationToken cancellationToken)
    {
        var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync(stream, SettingsJsonContext.Default.AppSettings, cancellationToken).ConfigureAwait(false);
        }
    }
}
