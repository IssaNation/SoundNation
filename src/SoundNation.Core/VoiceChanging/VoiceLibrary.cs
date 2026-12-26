using System.Collections.Immutable;
using System.Text.Json;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;
using SoundNation.Core.Storage;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// The voices of the voice changer: a folder for each, with the model, an optional index and a small file about it. They are in no
/// sound pack and in no backup.
/// </summary>
/// <remarks>
/// <para>All members can be called from any thread. Only one process may use the folder.</para>
/// <para>A folder is a voice once it has the voice's ID as its name. While a voice is copied, and while it is deleted, <c>.new</c> follows the
/// ID, and <see cref="Load"/> deletes what is left of that.</para>
/// </remarks>
public sealed class VoiceLibrary
{
    /// <summary>The most characters in the name of a voice.</summary>
    public const int MaxNameLength = 60;

    private const string ModelFileName = "voice.pth";
    private const string IndexFileName = "voice.index";
    private const string DocumentFileName = "voice.json";
    private const string UnfinishedSuffix = ".new";
    private const int MaxDocumentBytes = 64 << 10;
    private const int MaxOriginLength = 500;
    private const int CopyBufferBytes = 1 << 20;

    // What stays free on the disk after a copy, for everything else that runs.
    private const long SpareBytes = 100L << 20;

    // What this process is copying now, by its full path, whichever object does it.
    private static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _folder;
    private readonly Action<string> _log;

    // Held for every change but not for the copying, which can take minutes.
    private readonly Lock _gate = new();

    /// <param name="folder">The folder of voices. It need not exist.</param>
    /// <param name="log">Records an event. It never gets a name or a path of the user's.</param>
    public VoiceLibrary(string folder, Action<string> log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(log);
        _folder = Path.GetFullPath(folder);
        _log = log;
    }

    /// <summary>Gets or sets what finds out how much space is free for a folder, or <see langword="null"/> if nobody knows.</summary>
    internal Func<string, long?> FindFreeSpace { get; set; } = FreeSpaceOf;

    /// <summary>
    /// Reads which voices there are. A folder that is damaged or half copied is left out.
    /// </summary>
    /// <returns>The voices by name.</returns>
    public ImmutableArray<StoredVoice> Load()
    {
        lock (_gate)
        {
            var voices = new List<StoredVoice>();
            var damaged = 0;
            foreach (var path in ListFolders())
            {
                var name = Path.GetFileName(path);
                if (name.EndsWith(UnfinishedSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    DeleteLeftover(path, name[..^UnfinishedSuffix.Length]);
                }
                else if (IsId(name))
                {
                    if (TryRead(name) is { } voice)
                    {
                        voices.Add(voice);
                    }
                    else
                    {
                        damaged++;
                    }
                }
            }

            if (damaged > 0)
            {
                _log($"Folders of voices that cannot be used: {damaged}.");
            }

            return [.. voices.OrderBy(voice => voice.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(voice => voice.Id, StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Copies a voice into the folder of voices.
    /// </summary>
    /// <param name="voice">The voice. If its name is taken, a number follows it.</param>
    /// <param name="progress">Gets how much of it is copied, from 0 to 1.</param>
    /// <param name="cancellation">Ends it. Then nothing of the voice stays.</param>
    /// <returns>The voice as it is stored.</returns>
    /// <exception cref="IOException">It could not be copied. Nothing of it stays.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be copied. Nothing of it stays.</exception>
    public Task<StoredVoice> AddAsync(NewVoice voice, IProgress<double>? progress, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(voice);
        return Task.Run(() => CopyAsync(voice, progress, cancellation), cancellation);
    }

    /// <summary>
    /// Gives a voice another name.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <param name="name">The name. If another voice has it, a number follows it.</param>
    /// <exception cref="IOException">It could not be written, or there is no such voice.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void Rename(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
        {
            var folder = FindFolder(id);
            var document = ReadDocument(folder) ?? throw new IOException("The voice cannot be read.");
            WriteDocument(folder, document with { Name = FindFreeName(CleanName(name), except: id) });
        }
    }

    /// <summary>
    /// Deletes a voice with its files.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <exception cref="IOException">It could not be deleted, for example because it is in use, or there is no such voice. It may be gone from the
    /// list all the same.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be deleted.</exception>
    public void Remove(string id)
    {
        lock (_gate)
        {
            // Under another name first: so it is a voice with all of its files or none, and Load deletes later what cannot be deleted now.
            var folder = FindFolder(id);
            var leftover = folder + UnfinishedSuffix;
            Retry(() => Directory.Move(folder, leftover));
            Retry(() => Directory.Delete(leftover, recursive: true));
        }
    }

    /// <summary>
    /// Makes a name for a voice from any text.
    /// </summary>
    internal static string CleanName(string? name) =>
        LibraryNames.Clean(name, MaxNameLength) is { Length: > 0 } cleaned ? cleaned : Texts.VoiceChanger_VoiceName;

    private static string? CleanText(string? text) => LibraryNames.Clean(text, MaxOriginLength) is { Length: > 0 } cleaned ? cleaned : null;

    private static bool IsFileProblem(Exception exception) => exception is IOException or UnauthorizedAccessException;

    // Exactly as this class writes them, so that no other name can be one, and least of all a path.
    private static bool IsId(string? id) => Guid.TryParseExact(id, "N", out var guid) && guid.ToString("N") == id;

    private static void Retry(Action action) => FileRetry.RunAsync(action).GetAwaiter().GetResult();

    private static long? FreeSpaceOf(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is ArgumentException || IsFileProblem(exception))
        {
            // A folder on another PC has no drive. If that is too full, the copying fails.
            return null;
        }
    }

    private static FileStream OpenSource(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static VoiceDocument? ReadDocument(string folder)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(folder, DocumentFileName), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return stream.Length <= MaxDocumentBytes ? JsonSerializer.Deserialize(stream, VoiceJsonContext.Default.VoiceDocument) : null;
        }
        catch (Exception exception) when (exception is JsonException || IsFileProblem(exception))
        {
            return null;
        }
    }

    private static void WriteDocument(string folder, VoiceDocument document)
    {
        using var store = new JsonDocumentStore<VoiceDocument>(Path.Combine(folder, DocumentFileName), VoiceJsonContext.Default.VoiceDocument, new()
        {
            CreateDefault = () => new(),
            CreateReset = () => new(),
            Upgrade = read => read ?? new(),
            MaxFileBytes = MaxDocumentBytes,
        });
        store.SaveAsync(document).GetAwaiter().GetResult();
    }

    private async Task<StoredVoice> CopyAsync(NewVoice voice, IProgress<double>? progress, CancellationToken cancellation)
    {
        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(_folder, id);
        var unfinished = folder + UnfinishedSuffix;
        lock (Unfinished)
        {
            Unfinished.Add(unfinished);
        }

        try
        {
            await CopyFilesAsync(voice, unfinished, progress, cancellation).ConfigureAwait(false);
            lock (_gate)
            {
                cancellation.ThrowIfCancellationRequested();
                WriteDocument(unfinished, new()
                {
                    Name = FindFreeName(CleanName(voice.Name), except: null),
                    Origin = CleanText(voice.Origin),
                    License = CleanText(voice.License),
                    Tuning = new VoiceTuningSettings().With(voice.Tuning.Clamp()),
                });
                Retry(() => Directory.Move(unfinished, folder));
                return TryRead(id) ?? throw new IOException("The voice was copied but cannot be read.");
            }
        }
        finally
        {
            // Only left behind when it was not completed.
            TryDelete(unfinished);
            lock (Unfinished)
            {
                Unfinished.Remove(unfinished);
            }
        }
    }

    private async Task CopyFilesAsync(NewVoice voice, string target, IProgress<double>? progress, CancellationToken cancellation)
    {
        // Both are open before anything is copied, so that neither can change or go away meanwhile.
        var model = OpenSource(voice.Model);
        await using (model.ConfigureAwait(false))
        {
            if (model.Length is < VoiceFinder.MinModelBytes or > VoiceFinder.MaxModelBytes)
            {
                throw new IOException("The file does not have the size of a voice.");
            }

            var index = voice.Index is null ? null : OpenSource(voice.Index);
            await using ((index ?? Stream.Null).ConfigureAwait(false))
            {
                var total = model.Length + (index?.Length ?? 0);
                if (FindFreeSpace(_folder) - total < SpareBytes)
                {
                    throw new IOException("There is not enough free space for the voice.");
                }

                Directory.CreateDirectory(target);
                await CopyFileAsync(model, ModelFileName, 0).ConfigureAwait(false);
                if (index is not null)
                {
                    await CopyFileAsync(index, IndexFileName, model.Length).ConfigureAwait(false);
                }

                async Task CopyFileAsync(FileStream source, string name, long before)
                {
                    var copy = new FileStream(Path.Combine(target, name), FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous);
                    await using (copy.ConfigureAwait(false))
                    {
                        var buffer = new byte[CopyBufferBytes];
                        var copied = 0L;
                        while (await source.ReadAsync(buffer, cancellation).ConfigureAwait(false) is > 0 and var read)
                        {
                            await copy.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                            copied += read;
                            progress?.Report((double)(before + copied) / total);
                        }

                        // The new name of the folder must not reach the disk before the data does.
                        copy.Flush(flushToDisk: true);
                    }
                }
            }
        }
    }

    private List<string> ListFolders()
    {
        try
        {
            return Directory.Exists(_folder) ? [.. Directory.EnumerateDirectories(_folder)] : [];
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            _log($"The folder of voices could not be listed: {exception.GetType().Name}.");
            return [];
        }
    }

    private void DeleteLeftover(string path, string id)
    {
        bool isInUse;
        lock (Unfinished)
        {
            isInUse = Unfinished.Contains(path);
        }

        // Any other name is not from here.
        if (!isInUse && IsId(id))
        {
            TryDelete(path);
        }
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            // The next Load tries again.
            _log($"What is left of a voice could not be deleted: {exception.GetType().Name}.");
        }
    }

    private string FindFolder(string? id)
    {
        // A link leads out of the folder of voices.
        var folder = IsId(id) ? new DirectoryInfo(Path.Combine(_folder, id!)) : null;
        return folder is { Exists: true, LinkTarget: null } ? folder.FullName : throw new IOException("There is no such voice.");
    }

    private StoredVoice? TryRead(string id)
    {
        try
        {
            var folder = FindFolder(id);
            var model = new FileInfo(Path.Combine(folder, ModelFileName));
            if (model is not { Exists: true, Length: >= VoiceFinder.MinModelBytes and <= VoiceFinder.MaxModelBytes } || ReadDocument(folder) is not { } document)
            {
                return null;
            }

            var index = new FileInfo(Path.Combine(folder, IndexFileName));
            var hasIndex = index is { Exists: true, Length: > 0 };
            var usual = hasIndex ? VoiceTuning.Default : VoiceTuning.Default with { IndexRate = 0 };
            return new(id, CleanName(document.Name), model.FullName, hasIndex ? index.FullName : null, (document.Tuning ?? new()).Resolve(usual))
            {
                Origin = document.Origin,
                License = document.License,
                Bytes = model.Length + (hasIndex ? index.Length : 0),
            };
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            return null;
        }
    }

    // Only among the voices that can be used: nobody sees the name of another one.
    private string FindFreeName(string name, string? except)
    {
        var taken = ListFolders()
            .Select(path => Path.GetFileName(path))
            .Where(id => IsId(id) && id != except)
            .Select(id => TryRead(id)?.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var number = 2; taken.Contains(free); number++)
        {
            var end = $" ({number})";
            free = LibraryNames.Clean(name, MaxNameLength - end.Length) + end;
        }

        return free;
    }
}
