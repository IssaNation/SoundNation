using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SoundNation.Core.Storage;

namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// Fetches the engine of the voice changer in parts, puts it together in a folder of its own, and deletes it again.
/// </summary>
/// <remarks>
/// <para>The folder, the engine's home, has a file that says that it is SoundNation's, and up to three folders: what is being downloaded, an
/// engine that is not complete yet, and the engine. A complete one gets its name last, so there is never half an engine under it.</para>
/// <para>One thing at a time. All of it can take minutes, so none of it belongs on the UI thread.</para>
/// </remarks>
public sealed class EngineInstaller
{
    /// <summary>The name of the file that says that a folder is an engine's home.</summary>
    public const string MarkerFileName = "soundnation-engine.json";

    private const string EngineFolderName = "engine";
    private const string UnfinishedFolderName = "engine.new";
    private const string DownloadFolderName = "download";
    private const string HomeFolderName = "SoundNation voice engine";

    // The path of every file that a complete engine has. What else is in its folder is the user's.
    private const string FilesFileName = "soundnation-engine-files.txt";

    // Where the user's own files go when the engine is deleted.
    private const string KeptFolderName = "Your files";
    private const string UnfinishedExtension = ".new";
    private const int MaxMarkerBytes = 64 << 10;

    // What stays free for everything else that runs, and for what this does not count: compiled scripts, and that small files take more space.
    private const long SpareBytes = 1L << 30;

    // Unpacking a smaller one is over before anybody has read that it is happening.
    private const long LargePartBytes = 500L << 20;

    // A small file that is lost with the power is quickly written again, and each of ten thousand would take its time.
    private const long FlushedBytes = 1L << 20;

    // Where Python looks for its libraries. With this file it asks neither the registry nor the variables of this PC.
    private const string PathFile = @"runtime\python312._pth";
    private const string OwnLibraries = "python312.zip\n.\n";
    private const string AllLibraries = OwnLibraries + "Lib\\site-packages\n";

    private readonly EngineList _list;
    private readonly FileFetcher _fetcher;
    private readonly Func<string, CancellationToken, Task> _compile;
    private readonly string _unfinished;
    private readonly string _download;
    private readonly string _marker;

    /// <param name="home">The full path of the engine's home. It need not exist.</param>
    /// <param name="list">The parts of the engine.</param>
    /// <param name="fetcher">Downloads them.</param>
    /// <param name="compile">Lets the Python in an engine's folder compile the scripts in there, so that they start sooner. It can do nothing,
    /// and must not fail.</param>
    public EngineInstaller(string home, EngineList list, FileFetcher fetcher, Func<string, CancellationToken, Task> compile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(fetcher);
        ArgumentNullException.ThrowIfNull(compile);
        Home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        Engine = Path.Combine(Home, EngineFolderName);
        _list = list;
        _fetcher = fetcher;
        _compile = compile;
        _unfinished = Path.Combine(Home, UnfinishedFolderName);
        _download = Path.Combine(Home, DownloadFolderName);
        _marker = Path.Combine(Home, MarkerFileName);
    }

    /// <summary>Gets the full path of the engine's home.</summary>
    public string Home { get; }

    /// <summary>Gets the full path that the engine has once it is complete.</summary>
    public string Engine { get; }

    /// <summary>Gets how many bytes are downloaded for all of the engine.</summary>
    public long DownloadBytes => _list.DownloadBytes;

    /// <summary>Gets or sets what finds out how much space is free for a folder, or <see langword="null"/> if nobody knows.</summary>
    internal Func<string, long?> FindFreeSpace { get; set; } = FreeSpaceOf;

    /// <summary>Gets how much space has to be free if nothing is there yet.</summary>
    internal long AllNeededBytes => CountNeeded([], _ => 0, unpacked: 0);

    /// <summary>Gets a value indicating whether there is something in the home that is not from here, although nothing says that it is one.</summary>
    internal bool IsTaken => !File.Exists(_marker) && Directory.Exists(Home) && Directory.EnumerateFileSystemEntries(Home).Select(entry => Path.GetFileName(entry))
        .Any(name => name != MarkerFileName + UnfinishedExtension && !name.StartsWith(KeptFolderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds the home of an engine that SoundNation fetched.
    /// </summary>
    /// <param name="engine">The full path of any engine's folder.</param>
    /// <returns>The full path of its home, or <see langword="null"/> if it is one that the user brought.</returns>
    public static string? FindHome(string? engine) =>
        !string.IsNullOrWhiteSpace(engine)
        && string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(engine)), EngineFolderName, StringComparison.OrdinalIgnoreCase)
        && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(engine)) is { } home
        && File.Exists(Path.Combine(home, MarkerFileName))
            ? home
            : null;

    /// <summary>
    /// Gets the home that an engine gets in a folder that the user chose.
    /// </summary>
    /// <param name="folder">The full path of the folder. It can be such a home already.</param>
    public static string GetHomeIn(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return EngineFolder.IsOnThisPC(folder) && File.Exists(Path.Combine(folder, MarkerFileName)) ? folder : Path.Combine(folder, HomeFolderName);
    }

    /// <summary>
    /// Tells whether a folder is that of an engine that is not finished yet, although all of its files can be there already.
    /// </summary>
    /// <param name="engine">The full path of any engine's folder.</param>
    internal static bool IsUnfinished(string engine) =>
        string.Equals(Path.GetFileName(engine), UnfinishedFolderName, StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(Path.GetDirectoryName(engine)!, MarkerFileName));

    /// <summary>
    /// Looks how far it is.
    /// </summary>
    public InstallState Look() =>
        LookAtMarker() is null ? InstallState.None
        : Directory.Exists(Engine) ? InstallState.Finished
        : InstallState.Unfinished;

    /// <summary>
    /// Gets how many bytes are downloaded already.
    /// </summary>
    public long GetDownloadedBytes()
    {
        var finished = ReadFinished();
        return _list.Parts.Sum(part => finished.Contains(part.Sha256) ? part.Size : BytesOf(part));
    }

    /// <summary>
    /// Gets how much space has to be free for what is still to do. It is more than what stays in the end, because an archive and what was in it
    /// are there together for a while.
    /// </summary>
    public long GetNeededBytes()
    {
        var finished = ReadFinished();
        var unpacked = finished.Count == 0 ? 0 : _list.Parts.Where(part => finished.Contains(part.Sha256)).Sum(part => part.Folder is null ? part.Size : part.Unpacked);
        return CountNeeded(finished, BytesOf, Math.Max(0, SizeOf(_unfinished) - unpacked));
    }

    /// <summary>
    /// Fetches the engine, or what is missing of it.
    /// </summary>
    /// <param name="progress">Gets how far it is, on any thread and very often.</param>
    /// <param name="cancellation">Ends it. What is there stays for the next time.</param>
    /// <returns>The full path of the engine's folder.</returns>
    /// <exception cref="FetchException">It did not work. What is there stays for the next time.</exception>
    public Task<string> InstallAsync(Action<InstallProgress>? progress, CancellationToken cancellation) => Task.Run(
        async () =>
        {
            try
            {
                if (Look() != InstallState.Finished)
                {
                    await PutTogetherAsync(progress, cancellation).ConfigureAwait(false);
                }

                return Engine;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw FetchException.FromDisk(exception);
            }
        },
        cancellation);

    /// <summary>
    /// Deletes the engine and what was downloaded for it. Only what this class makes is deleted, and only from a folder that it has made. Files
    /// that the user has put into the engine's folder, such as voices, stay in a folder of their own.
    /// </summary>
    /// <param name="home">The full path of the engine's home.</param>
    /// <exception cref="FetchException">Something could not be deleted, for example because it is in use. The engine is still complete then,
    /// or there is none any more; this can be tried again.</exception>
    public static void Delete(string home)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        var (marker, engine, unfinished) = (Path.Combine(home, MarkerFileName), Path.Combine(home, EngineFolderName), Path.Combine(home, UnfinishedFolderName));
        try
        {
            if (!File.Exists(marker))
            {
                return;
            }

            var files = Path.Combine(home, FilesFileName);
            if (Directory.Exists(engine))
            {
                DeleteFolder(unfinished);
                KeepOthers(home, engine, files);
                Retry(() => Directory.Move(engine, unfinished));
            }

            // Whatever stays now is worth nothing.
            WriteMarker(marker, new(string.Empty, []));
            DeleteFolder(unfinished);
            DeleteFolder(Path.Combine(home, DownloadFolderName));
            Retry(() => File.Delete(files));
            Retry(() => File.Delete(marker));
            if (!Directory.EnumerateFileSystemEntries(home).Any())
            {
                Retry(() => Directory.Delete(home));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw FetchException.FromDisk(exception);
        }
    }

    private static long? FreeSpaceOf(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Retry(Action action) => FileRetry.RunAsync(action).GetAwaiter().GetResult();

    // Without going through a link: what is behind one is not in the folder.
    private static IEnumerable<FileInfo> FilesIn(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint });

    private static long SizeOf(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? FilesIn(folder).Sum(file => file.Length) : 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // People who know RVC put their voices into its folders. What Python writes there by itself is not worth keeping.
    private static void KeepOthers(string home, string engine, string files)
    {
        if (!File.Exists(files))
        {
            return;
        }

        var known = File.ReadAllLines(files).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = FilesIn(engine)
            .Select(file => Path.GetRelativePath(engine, file.FullName))
            .Where(file => !known.Contains(file) && !file.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var kept = Path.Combine(home, KeptFolderName);
        for (var number = 2; Directory.Exists(kept); number++)
        {
            kept = Path.Combine(home, string.Create(CultureInfo.InvariantCulture, $"{KeptFolderName} {number}"));
        }

        foreach (var file in others)
        {
            var target = Path.Combine(kept, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retry(() => File.Move(Path.Combine(engine, file), target));
        }
    }

    // It never goes through a link: of one in the folder, or in its place, only the link itself is deleted. .NET deletes the first and
    // complains all the same, so the next try gets further.
    private static void DeleteFolder(string folder)
    {
        if (new DirectoryInfo(folder) is { Exists: true } found)
        {
            Retry(() => found.Delete(recursive: found.LinkTarget is null));
        }
    }

    // The archives are known to the last byte. This is for the day when somebody puts another one on the list.
    private static string GetTarget(string root, string name)
    {
        var target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
        return target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !name.Contains(':')
            ? target
            : throw new InvalidDataException("An archive has a file that belongs somewhere else.");
    }

    private async Task PutTogetherAsync(Action<InstallProgress>? progress, CancellationToken cancellation)
    {
        var marker = ReadMarker();
        if (marker?.Engine != _list.Id)
        {
            if (IsTaken)
            {
                throw new FetchException(FetchProblem.Disk, "The engine's folder has something else in it.");
            }

            Directory.CreateDirectory(Home);
            marker = new(_list.Id, []);
            WriteMarker(_marker, marker);
            DeleteFolder(_unfinished);
            DeleteFolder(_download);
        }

        if (FindFreeSpace(Home) < GetNeededBytes())
        {
            throw new FetchException(FetchProblem.DiskFull, "There is not enough free space for the engine.");
        }

        Directory.CreateDirectory(_download);
        Directory.CreateDirectory(_unfinished);
        var done = 0L;
        foreach (var part in _list.Parts)
        {
            if (!marker.Finished.Contains(part.Sha256))
            {
                var before = done;
                var file = FileOf(part);
                await _fetcher.FetchAsync(part.Remote, file, bytes => progress?.Invoke(new(InstallStep.Downloading, before + bytes, DownloadBytes)), cancellation).ConfigureAwait(false);
                if (part.Folder is null)
                {
                    var target = GetTarget(_unfinished, part.File!);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Retry(() => File.Move(file, target, overwrite: true));
                }
                else
                {
                    Unpack(part, file, progress, cancellation);
                }

                // Only now the archive is not needed any more.
                marker = marker with { Finished = marker.Finished.Add(part.Sha256) };
                WriteMarker(_marker, marker);
                Retry(() => File.Delete(file));
            }

            done += part.Size;
        }

        progress?.Invoke(new(InstallStep.Finishing, 0, 0));
        await FinishAsync(cancellation).ConfigureAwait(false);
    }

    private void Unpack(EnginePart part, string file, Action<InstallProgress>? progress, CancellationToken cancellation)
    {
        var root = Path.GetFullPath(Path.Combine(_unfinished, part.Folder!.Replace('/', Path.DirectorySeparatorChar)));
        var buffer = new byte[1 << 20];
        var done = 0L;
        using var archive = ZipFile.OpenRead(file);
        foreach (var entry in archive.Entries.Where(entry => _list.Wants(entry.FullName)))
        {
            var target = GetTarget(root, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = entry.Open();

            // One that is there already is from a try that did not get to the end.
            using var copy = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0);
            while (source.Read(buffer) is > 0 and var read)
            {
                cancellation.ThrowIfCancellationRequested();
                done += read;
                if (done > part.Unpacked)
                {
                    break;
                }

                copy.Write(buffer.AsSpan(0, read));
                if (part.Unpacked >= LargePartBytes)
                {
                    progress?.Invoke(new(InstallStep.Unpacking, done, part.Unpacked));
                }
            }

            copy.Flush(flushToDisk: copy.Length >= FlushedBytes);
        }

        if (done != part.Unpacked)
        {
            throw new InvalidDataException($"The archive of {part.Name} has another size than it should.");
        }
    }

    private async Task FinishAsync(CancellationToken cancellation)
    {
        // While it compiles, Python can only load what is its own.
        var pathFile = Path.Combine(_unfinished, PathFile.Replace('\\', Path.DirectorySeparatorChar));
        await File.WriteAllTextAsync(pathFile, OwnLibraries, cancellation).ConfigureAwait(false);
        await _compile(_unfinished, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        await File.WriteAllTextAsync(pathFile, AllLibraries, cancellation).ConfigureAwait(false);
        if (!EngineFolder.IsEngine(_unfinished))
        {
            // Something has taken a file away. Nobody knows what else is gone, so all of it is fetched again.
            WriteMarker(_marker, new(_list.Id, []));
            throw new FetchException(FetchProblem.Disk, "The engine lacks a file that was there.");
        }

        var files = FilesIn(_unfinished).Select(file => Path.GetRelativePath(_unfinished, file.FullName));
        WriteSafely(Path.Combine(Home, FilesFileName), stream => stream.Write(Encoding.UTF8.GetBytes(string.Join('\n', files))));
        Retry(() => Directory.Move(_unfinished, Engine));
        DeleteFolder(_download);
    }

    // What is unpacked of the first part that is not finished is written over.
    private long CountNeeded(HashSet<string> finished, Func<EnginePart, long> findDownloaded, long unpacked)
    {
        var (used, most) = (0L, 0L);
        foreach (var part in _list.Parts.Where(part => !finished.Contains(part.Sha256)))
        {
            used += part.Size - findDownloaded(part);
            if (part.Folder is null)
            {
                most = Math.Max(most, used);
            }
            else
            {
                used += part.Unpacked - Math.Min(unpacked, part.Unpacked);
                most = Math.Max(most, used);
                used -= part.Size;
            }

            unpacked = 0;
        }

        return most + SpareBytes;
    }

    private string FileOf(EnginePart part) => Path.Combine(_download, part.Sha256 + ".part");

    private long BytesOf(EnginePart part) => new FileInfo(FileOf(part)) is { Exists: true } file ? Math.Min(file.Length, part.Size) : 0;

    // What is there from another list does not count.
    private HashSet<string> ReadFinished() => LookAtMarker() is { } marker && marker.Engine == _list.Id ? [.. marker.Finished] : [];

    // While another program has the file, nobody knows what is finished. That is no reason to say that nothing is there.
    private EngineMarker? LookAtMarker()
    {
        try
        {
            return ReadMarker();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(string.Empty, []);
        }
    }

    // A damaged one still says whose folder this is.
    private EngineMarker? ReadMarker()
    {
        var file = new FileInfo(_marker);
        if (!file.Exists)
        {
            return null;
        }

        try
        {
            byte[] content = [];
            if (file.Length <= MaxMarkerBytes)
            {
                Retry(() => content = File.ReadAllBytes(_marker));
            }

            var marker = JsonSerializer.Deserialize(content, FetchingJsonContext.Default.EngineMarker);
            return marker is { Engine: not null, Finished.IsDefault: false } ? marker : new(string.Empty, []);
        }
        catch (JsonException)
        {
            return new(string.Empty, []);
        }
    }

    private static void WriteMarker(string path, EngineMarker marker) =>
        WriteSafely(path, stream => JsonSerializer.Serialize(stream, marker, FetchingJsonContext.Default.EngineMarker));

    // The new one is complete on the disk before it takes the place of the old one.
    private static void WriteSafely(string path, Action<Stream> write)
    {
        var unfinished = path + UnfinishedExtension;
        using (var stream = new FileStream(unfinished, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }

        Retry(() => File.Move(unfinished, path, overwrite: true));
    }
}

/// <summary>
/// How far the engine of the voice changer is.
/// </summary>
public enum InstallState
{
    /// <summary>There is nothing.</summary>
    None,

    /// <summary>There is a part of it.</summary>
    Unfinished,

    /// <summary>It is complete.</summary>
    Finished,
}

/// <summary>
/// What is being done to get the engine.
/// </summary>
public enum InstallStep
{
    /// <summary>A part is downloaded and checked. This counts the bytes of all parts.</summary>
    Downloading,

    /// <summary>A large part is unpacked. This counts the bytes of that part.</summary>
    Unpacking,

    /// <summary>The last seconds, which nothing counts.</summary>
    Finishing,
}

/// <summary>
/// How far it is with the engine.
/// </summary>
/// <param name="Step">What is being done.</param>
/// <param name="Done">How much of that is done, in bytes.</param>
/// <param name="Total">How much that is in all.</param>
public readonly record struct InstallProgress(InstallStep Step, long Done, long Total);
