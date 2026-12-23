using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Backups;

/// <summary>
/// The backups of <c>library.json</c> and <c>settings.json</c>, each one ZIP file in a folder beside the library. The
/// sounds themselves are not copied: while a backup names a sound's file or picture, the library does not delete it.
/// </summary>
/// <remarks>
/// <para>Backups are made and restored only by <see cref="RunAtStart"/>, when nothing else has the files. While the
/// program runs, a restore is only noted down, in <c>restore.json</c>.</para>
/// <para>A restore that is interrupted is done again from its beginning by the next start, and ends the same.</para>
/// </remarks>
public sealed class BackupStore
{
    /// <summary>The name of the folder beside the library folder.</summary>
    public const string FolderName = "Backups";

    internal const string RequestFileName = "restore.json";

    private const string Extension = ".zip";
    private const string TimeFormat = "yyyyMMdd'T'HHmmss'Z'";
    private const string TempFileName = "backup.tmp";
    private const string RestoreSuffix = ".restore.tmp";
    private const int DailyBackupsKept = 10;
    private const int OtherBackupsKept = 5;

    private static readonly (BackupReason Reason, string Name)[] ReasonNames =
        [(BackupReason.Daily, "daily"), (BackupReason.NewVersion, "version"), (BackupReason.Restore, "restore")];

    private readonly string _folder;
    private readonly string _libraryPath;
    private readonly string _settingsPath;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;

    /// <summary>
    /// Creates a store. Nothing is read or written yet.
    /// </summary>
    /// <param name="libraryDirectory">The library folder.</param>
    /// <param name="settingsFilePath">The settings file.</param>
    /// <param name="clock">The clock; the system's if not given.</param>
    /// <param name="log">Called with a line for each notable event. The lines hold no paths and no sound names.</param>
    public BackupStore(string libraryDirectory, string settingsFilePath, TimeProvider? clock = null, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);
        _folder = FolderFor(libraryDirectory);
        _libraryPath = Path.Combine(Path.GetFullPath(libraryDirectory), SoundLibrary.DocumentFileName);
        _settingsPath = Path.GetFullPath(settingsFilePath);
        _clock = clock ?? TimeProvider.System;
        _log = log ?? (_ => { });
    }

    /// <summary>Gets or sets what is called before each change to a file, so that a test can stop there.</summary>
    internal Action<string>? BeforeStep { get; set; }

    private string RequestPath => Path.Combine(_folder, RequestFileName);

    /// <summary>
    /// Restores a backup if the user asked for it, else makes a backup if it is time for one. Call it once at each
    /// start, before the settings are read and the library is opened. It never throws: a start without a backup is
    /// better than none.
    /// </summary>
    /// <param name="appVersion">The version of SoundNation that is starting.</param>
    /// <returns>What the user has to know.</returns>
    public BackupStartReport RunAtStart(string appVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        try
        {
            return RunAtStartCore(appVersion);
        }
        catch (Exception exception)
        {
            _log($"Backups failed: {exception.GetType().Name} 0x{exception.HResult:X8}.");
            return new();
        }
    }

    /// <summary>
    /// Gets the backups, the newest first.
    /// </summary>
    /// <returns>The backups. One that cannot be read is in the list too.</returns>
    /// <exception cref="IOException">The folder cannot be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the folder was denied.</exception>
    public IReadOnlyList<Backup> List() => [.. ListFiles().Select(backup =>
    {
        try
        {
            var header = BackupFile.ReadHeader(PathOf(backup));
            return backup with
            {
                IsReadable = true,
                Sounds = header.Sounds,
                Parts = (header.LibrarySha256 is null ? BackupParts.None : BackupParts.Library)
                    | (header.SettingsSha256 is null ? BackupParts.None : BackupParts.Settings),
            };
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            return backup;
        }
    })];

    /// <summary>
    /// Notes down that the next start has to restore a backup, after checking that it can be.
    /// </summary>
    /// <param name="backup">The backup.</param>
    /// <param name="parts">What to restore.</param>
    /// <returns><see langword="null"/> if the program has to start again now; otherwise why the backup cannot be
    /// restored.</returns>
    /// <exception cref="IOException">The note could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the folder was denied.</exception>
    public RestoreOutcome? RequestRestore(Backup backup, BackupParts parts)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var request = new RestoreRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Backup = backup.FileName,
            Library = parts.HasFlag(BackupParts.Library),
            Settings = parts.HasFlag(BackupParts.Settings),
        };
        if (Prepare(request).Problem is { } problem)
        {
            return problem;
        }

        WriteFile(RequestPath + ".tmp", JsonSerializer.SerializeToUtf8Bytes(request, BackupJsonContext.Default.RestoreRequest));
        Move(RequestPath + ".tmp", RequestPath);
        return null;
    }

    /// <summary>
    /// Gets how much space files take that only stay because a backup names them.
    /// </summary>
    /// <param name="library">The open library.</param>
    /// <returns>The number of bytes, or <see langword="null"/> if a backup cannot be read. No file is deleted then.</returns>
    public long? MeasureFilesOnlyBackupsNeed(SoundLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (FindHashes(_folder) is not { } hashes)
        {
            return null;
        }

        foreach (var sound in library.Snapshot.Sounds)
        {
            hashes.Remove(sound.Media?.Sha256 ?? "");
            hashes.Remove(sound.Image?.Sha256 ?? "");
        }

        try
        {
            return SoundLibrary.ContentFolderNames
                .Select(name => new DirectoryInfo(Path.Combine(Path.GetDirectoryName(_libraryPath)!, name)))
                .Where(folder => folder.Exists)
                .SelectMany(folder => folder.EnumerateFiles())
                .Where(file => hashes.Contains(Path.GetFileNameWithoutExtension(file.Name)))
                .Sum(file => file.Length);
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes all backups. Files that only they needed go when the library is opened the next time.
    /// </summary>
    /// <exception cref="IOException">A backup could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a backup was denied.</exception>
    public void DeleteAll()
    {
        foreach (var backup in ListFiles())
        {
            File.Delete(PathOf(backup));
        }
    }

    /// <summary>
    /// Gets the folder with the backups of a library.
    /// </summary>
    internal static string FolderFor(string libraryDirectory)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(libraryDirectory));
        return Path.Combine(Path.GetDirectoryName(directory) ?? directory, FolderName);
    }

    /// <summary>
    /// Gets the content of every sound file and picture that a backup names. Those files must stay.
    /// </summary>
    /// <param name="folder">The folder with the backups.</param>
    /// <returns>The hashes, or <see langword="null"/> if they cannot all be known, so that every file must stay.</returns>
    internal static HashSet<string>? FindHashes(string folder)
    {
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            // Whatever their name is: the user may have renamed one to keep it.
            foreach (var path in FindZipFiles(folder))
            {
                if (BackupFile.Read(path).Library is not { } content)
                {
                    continue;
                }

                // As careful as with the library itself: a sound that says nothing about its file may be the one that
                // needs it.
                var document = Parse(content, LibraryJson.Context.LibraryDocument);
                if (document is null
                    || document.SchemaVersion > LibraryDocument.CurrentSchemaVersion
                    || LibraryRepair.Apply(document).Repairs > 0
                    || document.Sounds.Any(sound => sound.Media is null))
                {
                    return null;
                }

                hashes.UnionWith(document.Sounds.Select(sound => sound.Media!.Sha256));
                hashes.UnionWith(document.Sounds.Select(sound => sound.Image?.Sha256).OfType<string>());
            }

            return hashes;
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            return null;
        }
    }

    internal BackupStartReport RunAtStartCore(string appVersion)
    {
        BackupStartReport? report = null;
        if (File.Exists(RequestPath))
        {
            report = Restore(appVersion);
            _log($"Restoring a backup: {report?.Restore?.ToString() ?? "done before"}, {report?.Parts}.");
        }

        // A restore has just made one.
        if (report?.Restore != RestoreOutcome.Restored)
        {
            MakeBackupIfDue(appVersion);
        }
        else
        {
            TryDeleteOldBackups();
        }

        return report ?? new();
    }

    private static bool IsFileProblem(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException;

    private static string NameOf(BackupReason reason) => Array.Find(ReasonNames, known => known.Reason == reason).Name;

    // Only a folder that is not there has no backups. One that cannot be looked into throws.
    private static string[] FindZipFiles(string folder)
    {
        try
        {
            return Directory.GetFiles(folder, "*" + Extension);
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static void WriteFile(string path, byte[] content)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(content);

        // The rename that follows must not reach the disk before the data does.
        stream.Flush(flushToDisk: true);
    }

    private static void Move(string from, string to) =>
        FileRetry.RunAsync(() => File.Move(from, to, overwrite: true)).GetAwaiter().GetResult();

    private static byte[]? ReadIfThere(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > LibraryJson.MaxFileBytes)
            {
                throw new IOException("The file is too large for a backup.");
            }

            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return content;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static T? Parse<T>(byte[]? json, JsonTypeInfo<T> type)
        where T : class
    {
        // Some editors put a byte order mark in front, which only reading from a stream skips.
        var isMarked = json.AsSpan().StartsWith("\uFEFF"u8);
        try
        {
            return json is null ? null : JsonSerializer.Deserialize(json.AsSpan(isMarked ? 3 : 0), type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The part of the file every build can read.
    private static bool IsFromNewerBuild(byte[]? library) =>
        Parse(library, LibraryJson.Context.LibraryHeader)?.MinimumWriterVersion > LibraryDocument.CurrentSchemaVersion;

    private string PathOf(Backup backup) => Path.Combine(_folder, backup.FileName);

    // The newest first. Only names this program gives, so nothing else in the folder is listed or deleted: the user may
    // have renamed one to keep it.
    private List<Backup> ListFiles()
    {
        var backups = new List<(Backup Backup, int Number)>();
        foreach (var path in FindZipFiles(_folder))
        {
            // Two backups of the same second get -2, -3 and so on.
            var number = 1;
            var parts = Path.GetFileNameWithoutExtension(path).Split('-');
            if ((parts.Length == 2 || (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out number)))
                && DateTimeOffset.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var createdUtc)
                && Array.FindIndex(ReasonNames, known => known.Name == parts[1]) is >= 0 and var reason)
            {
                backups.Add((new(Path.GetFileName(path), createdUtc, ReasonNames[reason].Reason), number));
            }
        }

        return [.. backups.OrderByDescending(backup => backup.Backup.CreatedUtc).ThenByDescending(backup => backup.Number).Select(backup => backup.Backup)];
    }

    private BackupFile? TryRead(Backup backup)
    {
        try
        {
            return BackupFile.Read(PathOf(backup));
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            return null;
        }
    }

    // The files as the program would load them now: without library.json it takes the copy of the save before.
    private BackupFile ReadPresentFiles(BackupHeader header)
    {
        var library = ReadIfThere(_libraryPath) ?? ReadIfThere(_libraryPath + JsonDocumentStore<LibraryDocument>.PreviousCopySuffix);
        var sounds = Parse(library, LibraryJson.Context.LibraryDocument)?.Sounds;
        return new(
            header with { Sounds = sounds is { IsDefault: false } known ? known.Length : null },
            library,
            ReadIfThere(_settingsPath));
    }

    private void MakeBackupIfDue(string appVersion)
    {
        try
        {
            var backups = ListFiles();
            var last = backups.Count == 0 ? null : TryRead(backups[0]);
            var isNewVersion = last?.Header.AppVersion is { } lastVersion && lastVersion != appVersion;
            var reason = isNewVersion ? BackupReason.NewVersion : BackupReason.Daily;
            var today = _clock.GetLocalNow().Date;
            if (!isNewVersion && backups.Exists(backup =>
                backup.Reason == reason && TimeZoneInfo.ConvertTime(backup.CreatedUtc, _clock.LocalTimeZone).Date == today))
            {
                return;
            }

            // A new version always gets one, also to note that it was here.
            var present = ReadPresentFiles(new() { AppVersion = appVersion, Reason = NameOf(reason) });
            if (present is { Library: null, Settings: null } || (!isNewVersion && last?.HasSameFiles(present) == true))
            {
                return;
            }

            Write(present);
            DeleteOldBackups();
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"No backup could be made: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }
    }

    // The temporary file always has the same name, so one that an interrupted start left is written over.
    private void Write(BackupFile backup)
    {
        Directory.CreateDirectory(_folder);
        var tempPath = Path.Combine(_folder, TempFileName);
        Step("write a backup");
        backup.Write(tempPath);
        if (!BackupFile.Read(tempPath).HasSameFiles(backup))
        {
            throw new InvalidDataException("The backup does not hold what was written.");
        }

        var time = _clock.GetUtcNow().ToString(TimeFormat, CultureInfo.InvariantCulture);
        var reason = backup.Header.Reason;

        // Numbered over all reasons, so that the order of two from the same second is known.
        var number = FindZipFiles(_folder).Count(path => Path.GetFileName(path).StartsWith(time, StringComparison.Ordinal)) + 1;
        var name = number == 1 ? $"{time}-{reason}" : string.Create(CultureInfo.InvariantCulture, $"{time}-{reason}-{number}");
        Step("give the backup its name");
        Move(tempPath, Path.Combine(_folder, name + Extension));
    }

    private void DeleteOldBackups()
    {
        var backups = ListFiles();
        var old = backups.Where(backup => backup.Reason == BackupReason.Daily).Skip(DailyBackupsKept)
            .Concat(backups.Where(backup => backup.Reason != BackupReason.Daily).Skip(OtherBackupsKept));
        foreach (var backup in old)
        {
            Step("delete an old backup");
            File.Delete(PathOf(backup));
        }
    }

    private void TryDeleteOldBackups()
    {
        try
        {
            DeleteOldBackups();
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"An old backup could not be deleted: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }
    }

    private void Step(string name) => BeforeStep?.Invoke(name);

    // ---- Restoring ----

    // Returns null when it was done at an earlier start, whose request could not be deleted.
    private BackupStartReport? Restore(string appVersion)
    {
        BackupStartReport? report = new(RestoreOutcome.BackupUnusable);
        try
        {
            if (Parse(ReadIfThere(RequestPath), BackupJsonContext.Default.RestoreRequest) is { } request)
            {
                report = report with
                {
                    Parts = (request.Library ? BackupParts.Library : BackupParts.None) | (request.Settings ? BackupParts.Settings : BackupParts.None),
                    BackupUtc = ListFiles().Find(backup => backup.FileName == request.Backup)?.CreatedUtc,
                };
                var (problem, files) = Prepare(request);
                report = report with { Restore = problem ?? RestoreOutcome.Failed };
                if (problem is null)
                {
                    using var libraryLock = request.Library ? LockLibrary() : null;

                    // Made by an earlier start that was interrupted, or that could not delete the request.
                    var saved = request.Id is null ? null : ListFiles().Select(TryRead).FirstOrDefault(known => known?.Header.RestoreId == request.Id);
                    report = saved is not null && HasChangedSince(saved, files) ? null : report with
                    {
                        Restore = saved is null && !TrySavePresentState(request, appVersion) ? RestoreOutcome.PresentStateNotSaved
                            : !TryReplace(files, saved) ? RestoreOutcome.Failed
                            : RestoreOutcome.Restored,
                    };
                }
            }
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"A restore did not begin: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }

        // Also when it failed: at a later start the user has other files, and may not want it any more.
        Step("delete the request");
        TryDelete(RequestPath);
        return report;
    }

    // A copy of the program in another Windows session is not kept out by this one, and would save its own state over
    // what is restored.
    private FileStream LockLibrary()
    {
        FileStream? taken = null;
        FileRetry.RunAsync(() => taken = SoundLibrary.LockFolder(Path.GetDirectoryName(_libraryPath)!)).GetAwaiter().GetResult();
        return taken!;
    }

    // What the files will hold, or why they cannot be restored. Changes nothing.
    private (RestoreOutcome? Problem, List<(string Path, byte[] Content)> Files) Prepare(RestoreRequest request)
    {
        var files = new List<(string Path, byte[] Content)>();
        BackupFile? backup = null;
        try
        {
            // By a name from the list, so that a changed request cannot name a file elsewhere.
            backup = ListFiles().Find(known => known.FileName == request.Backup) is { } known ? BackupFile.Read(PathOf(known)) : null;
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"The backup to restore could not be read: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }

        if (backup is null)
        {
            return (RestoreOutcome.BackupUnusable, files);
        }

        if (request.Library)
        {
            if (IsFromNewerBuild(backup.Library))
            {
                return (RestoreOutcome.BackupIsNewer, files);
            }

            if (Parse(backup.Library, LibraryJson.Context.LibraryDocument) is null)
            {
                return (RestoreOutcome.BackupUnusable, files);
            }

            files.Add((_libraryPath, backup.Library!));
        }

        try
        {
            if (request.Library && IsFromNewerBuild(ReadPresentFiles(new()).Library))
            {
                return (RestoreOutcome.LibraryIsNewer, files);
            }

            if (request.Settings)
            {
                if (Parse(backup.Settings, SettingsJsonContext.Default.AppSettings) is not { } settings)
                {
                    return (RestoreOutcome.BackupUnusable, files);
                }

                files.Add((_settingsPath, JsonSerializer.SerializeToUtf8Bytes(Adjust(settings), SettingsJsonContext.Default.AppSettings)));
            }
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            // What is there cannot be read, so it cannot be backed up either.
            return (RestoreOutcome.PresentStateNotSaved, files);
        }

        return (files.Count == 0 ? RestoreOutcome.BackupUnusable : null, files);
    }

    // Restoring must not open a microphone, repeat an approval of something risky, or turn update checks on that are
    // off now. A switch of the output that is still to be taken back is about this PC as it is now.
    private AppSettings Adjust(AppSettings restored)
    {
        var present = Parse(ReadIfThere(_settingsPath), SettingsJsonContext.Default.AppSettings);
        return restored with
        {
            Updates = present?.Updates ?? new(),
            Profiles = restored.Profiles with { Output = present?.Profiles.Output },
            Audio = restored.Audio with
            {
                VoiceSource = VoiceSourceChoice.None,
                AllowedFeedbackPair = null,
                Channels = restored.Audio.Channels with { Microphone = restored.Audio.Channels.Microphone with { Muted = true } },
            },
        };
    }

    // An interrupted restore leaves each file as it was or restored. Anything else was made by the program, which has run
    // since, so the restore is over, and the user must not lose what they did after it.
    private bool HasChangedSince(BackupFile saved, List<(string Path, byte[] Content)> files)
    {
        var present = ReadPresentFiles(new());
        return !IsKnown(_libraryPath, present.Library, saved.Library) || !IsKnown(_settingsPath, present.Settings, saved.Settings);

        bool IsKnown(string path, byte[]? content, byte[]? before) =>
            BackupFile.AreEqual(content, before) || files.Exists(file => file.Path == path && BackupFile.AreEqual(file.Content, content));
    }

    private bool TrySavePresentState(RestoreRequest request, string appVersion)
    {
        try
        {
            var present = ReadPresentFiles(new() { AppVersion = appVersion, Reason = NameOf(BackupReason.Restore), RestoreId = request.Id });
            if (present is not { Library: null, Settings: null })
            {
                // No old backup is deleted yet: the one to restore may be the oldest.
                Write(present);
            }

            return true;
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"The present state could not be backed up: {exception.GetType().Name} 0x{exception.HResult:X8}.");
            return false;
        }
    }

    private bool TryReplace(List<(string Path, byte[] Content)> files, BackupFile? saved)
    {
        var replaced = new List<(string Path, byte[]? Before)>();
        try
        {
            // First everything that can fail for lack of space.
            foreach (var (path, content) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Step("write a restored file");
                WriteFile(path + RestoreSuffix, content);
            }

            foreach (var (path, _) in files)
            {
                // After an interruption the file may be restored already. What it was is in the backup made before.
                var before = saved is null ? ReadIfThere(path) : path == _libraryPath ? saved.Library : saved.Settings;
                Step("put a restored file in place");
                Move(path + RestoreSuffix, path);
                replaced.Add((path, before));
            }

            return true;
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"A backup could not be restored: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }

        // Half a restore is worse than none.
        foreach (var (path, before) in replaced)
        {
            PutBack(path, before);
        }

        foreach (var (path, _) in files)
        {
            TryDelete(path + RestoreSuffix);
        }

        return false;
    }

    private void PutBack(string path, byte[]? content)
    {
        if (content is null)
        {
            TryDelete(path);
            return;
        }

        try
        {
            WriteFile(path + RestoreSuffix, content);
            Move(path + RestoreSuffix, path);
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"{Path.GetFileName(path)} could not be put back: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            FileRetry.RunAsync(() => File.Delete(path)).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"{Path.GetFileName(path)} could not be deleted: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }
    }
}
