using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;

namespace SoundNation.Audio.Library;

/// <summary>
/// Adds sound files to the library: copies each file, decodes the copy, and only then makes it a sound.
/// So a file that cannot be played never gets into the library.
/// </summary>
/// <remarks>
/// It decodes with the threads of the <see cref="SoundCache"/>, which keeps the decoded sound if there
/// is room, so a new sound can be played at once. Sounds the user plays meanwhile go first.
/// </remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore has no handle to free unless its wait handle is used.")]
public sealed class SoundImporter
{
    private const int FilesAtOnce = 2;
    private const int MaxFolderDepth = 16;

    private readonly SoundLibrary _library;
    private readonly SoundCache _cache;
    private readonly SemaphoreSlim _oneImport = new(1, 1);

    /// <summary>
    /// Creates an importer. Use a single one per library.
    /// </summary>
    /// <param name="library">The library to add to.</param>
    /// <param name="cache">The cache of the same library.</param>
    public SoundImporter(SoundLibrary library, SoundCache cache)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(cache);
        _library = library;
        _cache = cache;
    }

    /// <summary>The most files one import takes.</summary>
    internal int MaxFiles { get; init; } = 5000;

    /// <summary>The largest file taken, in bytes.</summary>
    internal long MaxFileBytes { get; init; } = 2L << 30;

    /// <summary>
    /// Imports files, and the sound files in folders and the folders in them. The originals are only
    /// read. One bad file does not stop the others. Imports started while one is running wait for it.
    /// </summary>
    /// <param name="paths">The files and folders. From a folder only files with a known extension are
    /// taken, sorted by path, at most 16 folders deep. Hidden files and linked folders are left out.</param>
    /// <param name="board">A board to put the sounds on, also those the library had already.</param>
    /// <param name="asFavorites">Whether to make the sounds favorites, also those the library had already.</param>
    /// <param name="progress">Told about each file that is done.</param>
    /// <param name="cancellationToken">Stops the import. Sounds added until then stay, and the other files
    /// are reported as cancelled.</param>
    /// <returns>What became of each file.</returns>
    /// <exception cref="LibraryReadOnlyException">The library cannot be changed.</exception>
    /// <exception cref="OperationCanceledException">The import was cancelled before its first file.</exception>
    /// <exception cref="ObjectDisposedException">The library was closed.</exception>
    public Task<SoundImportReport> ImportAsync(
        IEnumerable<string> paths,
        BoardId? board = null,
        bool asFavorites = false,
        IProgress<SoundImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (_library.ReadOnlyReason != LibraryReadOnlyReason.None)
        {
            throw new LibraryReadOnlyException(_library.ReadOnlyReason);
        }

        // Looking through folders can take a while, so not on the caller's thread.
        var given = paths.ToList();
        return Task.Run(() => ImportCoreAsync(given, board, asFavorites, progress, cancellationToken), cancellationToken);
    }

    private static SoundImportResult Failed(string path, SoundLoadResult load)
    {
        var outcome = load.Outcome switch
        {
            SoundLoadOutcome.Missing => SoundImportOutcome.Missing,
            SoundLoadOutcome.Damaged => SoundImportOutcome.Damaged,
            SoundLoadOutcome.Unsupported => SoundImportOutcome.Unsupported,
            SoundLoadOutcome.TooLong => SoundImportOutcome.TooLong,
            SoundLoadOutcome.TimedOut => SoundImportOutcome.TimedOut,
            SoundLoadOutcome.Cancelled => SoundImportOutcome.Cancelled,
            _ => SoundImportOutcome.FileError,
        };
        return new(path, outcome) { Message = load.Message };
    }

    private async Task<SoundImportReport> ImportCoreAsync(
        List<string> paths,
        BoardId? board,
        bool asFavorites,
        IProgress<SoundImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        await _oneImport.WaitAsync(cancellationToken).ConfigureAwait(false);
        var underWay = new Queue<Task<Candidate>>();
        try
        {
            var (files, hasMore) = FindFiles(paths, cancellationToken);
            var results = new List<SoundImportResult>(files.Count);
            var started = 0;
            while (results.Count < files.Count)
            {
                while (started < files.Count && underWay.Count < FilesAtOnce)
                {
                    underWay.Enqueue(PrepareAsync(files[started++], cancellationToken));
                }

                // Added here one after another, so the sounds keep the order of the files, and the same
                // content given twice is noticed.
                using var candidate = await underWay.Dequeue().ConfigureAwait(false);
                results.Add(Add(candidate, board, asFavorites, cancellationToken));
                progress?.Report(new(results.Count, files.Count, results[^1]));
            }

            return new(results, hasMore);
        }
        finally
        {
            // Only after an unexpected error is anything left here. Its copy is deleted again.
            foreach (var task in underWay)
            {
                try
                {
                    (await task.ConfigureAwait(false)).Dispose();
                }
                catch (Exception)
                {
                    // The first error is the one that is reported.
                }
            }

            _oneImport.Release();
        }
    }

    // Copies and decodes a file. It is not in the library yet, so it can still be given up without a trace.
    private async Task<Candidate> PrepareAsync(string path, CancellationToken cancellationToken)
    {
        StoredMedia? stored = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                return new(path, new(SoundLoadOutcome.FileError)) { IsTooLarge = true };
            }

            if (!MediaFormats.IsSupported(Path.GetExtension(path)))
            {
                return new(path, new(SoundLoadOutcome.Unsupported) { Message = Texts.File_UnknownExtension });
            }

            stored = await _library.Media.StoreAsync(path, cancellationToken).ConfigureAwait(false);
            if (FindSound(stored) is not null)
            {
                await RestoreAsync(stored.Media, path, cancellationToken).ConfigureAwait(false);
                return new(path, new(SoundLoadOutcome.Loaded)) { Stored = stored };
            }

            var load = await _cache.LoadImportedAsync(stored.Media, cancellationToken).ConfigureAwait(false);
            return new(path, load) { Stored = stored };
        }
        catch (OperationCanceledException)
        {
            return GiveUp(new(SoundLoadOutcome.Cancelled));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return GiveUp(new(SoundLoadOutcome.Missing) { Message = Texts.File_Missing });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GiveUp(new(SoundLoadOutcome.FileError) { Message = DecodeMessages.FileError(exception) });
        }

        Candidate GiveUp(SoundLoadResult result)
        {
            if (stored is not null)
            {
                _cache.DropIfUnused(stored.Media.Sha256);
                stored.Dispose();
            }

            return new(path, result);
        }
    }

    // The same content under another extension is another file in the library, which does not bring back the
    // one a sound is missing.
    private async Task RestoreAsync(SoundMedia imported, string path, CancellationToken cancellationToken)
    {
        foreach (var sound in _library.Snapshot.SoundsWithContent(imported.Sha256).Where(sound => sound.Media!.FileName != imported.FileName))
        {
            // Looked at again only when it seems to be there: a file known to be damaged would count as good.
            var state = _library.GetMediaState(sound.Id);
            state = state == MediaState.Available ? _library.CheckMedia(sound.Id) : state;
            if (state is MediaState.Missing or MediaState.Damaged)
            {
                await _library.RelinkFromFileAsync(sound.Id, path, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private SoundImportResult Add(Candidate candidate, BoardId? board, bool asFavorites, CancellationToken cancellationToken)
    {
        var (path, load) = candidate;
        if (candidate.IsTooLarge)
        {
            return new(path, SoundImportOutcome.TooLarge) { Message = Texts.File_TooLarge };
        }

        if (candidate.Stored is not { } stored)
        {
            return Failed(path, load);
        }

        if (cancellationToken.IsCancellationRequested || load.Outcome != SoundLoadOutcome.Loaded)
        {
            _cache.DropIfUnused(stored.Media.Sha256);
            return cancellationToken.IsCancellationRequested ? new(path, SoundImportOutcome.Cancelled) : Failed(path, load);
        }

        if (FindSound(stored) is { } existing)
        {
            if (board is { } target)
            {
                _library.AddToBoard(target, existing.Id);
            }

            if (asFavorites && existing.IsFavorite != true)
            {
                _library.SetSoundFavorite(existing.Id, true);
            }

            return new(path, SoundImportOutcome.AlreadyInLibrary) { Sound = existing.Id };
        }

        var sound = _library.AddSound(stored, load.Analysis, board: board, isFavorite: asFavorites);
        return new(path, SoundImportOutcome.Added) { Sound = sound.Id, Warnings = load.Warnings };
    }

    private Sound? FindSound(StoredMedia stored) => _library.Snapshot.SoundsWithContent(stored.Media.Sha256).FirstOrDefault();

    // Files given by name are always tried, so each gets a result. A file found twice is taken once.
    private (List<string> Files, bool HasMore) FindFiles(List<string> paths, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            // One more than allowed, to know whether there are more.
            var room = MaxFiles - files.Count + 1;
            IEnumerable<string> found =
                Directory.Exists(path) ? FilesIn(Path.GetFullPath(path), room, seen, cancellationToken)
                : File.Exists(path) ? [Path.GetFullPath(path)]
                : [path];
            files.AddRange(found.Where(file => seen.Add(file)).Take(room));
            if (files.Count > MaxFiles)
            {
                files.RemoveRange(MaxFiles, files.Count - MaxFiles);
                return (files, true);
            }
        }

        return (files, false);
    }

    private static List<string> FilesIn(string folder, int limit, HashSet<string> seen, CancellationToken cancellationToken)
    {
        // A linked folder can lead back to where the search came from. A linked file cannot, and files
        // kept in OneDrive look like links.
        var entries = new FileSystemEnumerable<string>(
            folder,
            (ref entry) => entry.ToFullPath(),
            new() { RecurseSubdirectories = true, MaxRecursionDepth = MaxFolderDepth, IgnoreInaccessible = true })
        {
            ShouldIncludePredicate = (ref entry) => !entry.IsDirectory && MediaFormats.IsSupported(Path.GetExtension(entry.FileName).ToString()),
            ShouldRecursePredicate = (ref entry) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (entry.Attributes & FileAttributes.ReparsePoint) == 0;
            },
        };
        var files = new List<string>();
        try
        {
            files.AddRange(entries.Where(file => !seen.Contains(file)).Take(limit));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The folder itself is reported, as a file that cannot be read would be.
            files.Add(folder);
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }

    // A file that was looked at, and its copy if it got that far.
    private sealed record Candidate(string Path, SoundLoadResult Load) : IDisposable
    {
        public StoredMedia? Stored { get; init; }

        public bool IsTooLarge { get; init; }

        public void Dispose() => Stored?.Dispose();
    }
}
