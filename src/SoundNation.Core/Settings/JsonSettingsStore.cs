using System.Text.Json;

namespace SoundNation.Core.Settings;

/// <summary>
/// Stores <see cref="AppSettings"/> as a JSON file. Saves write a temporary file next to the
/// target and then replace the target in one rename, so a crash never leaves half a file.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    /// <summary>
    /// The suffix of the copy kept aside when the stored document cannot be read.
    /// </summary>
    public const string UnreadableSuffix = ".unreadable";

    private const string TempSuffix = ".tmp";

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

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
        // older version go here, one step per version. A newer version is left untouched.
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
            return new AppSettings();
        }
        catch (DirectoryNotFoundException)
        {
            return new AppSettings();
        }
        catch (JsonException)
        {
            // Keep the user's file for inspection or recovery instead of overwriting it on the next save.
            File.Move(_filePath, _filePath + UnreadableSuffix, overwrite: true);
            return new AppSettings();
        }

        return Upgrade(settings ?? new AppSettings());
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
