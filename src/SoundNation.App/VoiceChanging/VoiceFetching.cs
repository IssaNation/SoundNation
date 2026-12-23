using System.Collections.Immutable;
using System.Globalization;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Downloads free voices and adds them to those of the voice changer.
/// </summary>
/// <param name="catalog">The voices that there are.</param>
/// <param name="fetcher">Downloads them.</param>
/// <param name="folder">Where the files are until a voice is complete.</param>
/// <param name="changer">Gets the voices.</param>
/// <param name="log">Records an event.</param>
internal sealed class VoiceFetching(VoiceCatalog catalog, FileFetcher fetcher, string folder, IVoiceChanging changer, Action<string> log)
{
    private const string Extension = ".part";

    /// <summary>Gets the voices that there are.</summary>
    public VoiceCatalog Catalog => catalog;

    /// <summary>
    /// Deletes what is left of an earlier time, and nothing else that is in the folder. It runs in the background.
    /// </summary>
    public Task CleanAsync() => Task.Run(() => TryDelete(() =>
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Where(file => Path.GetFileNameWithoutExtension(file) is { Length: 64 } name && name.All(char.IsAsciiHexDigit)))
        {
            File.Delete(file);
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }));

    /// <summary>
    /// Downloads voices and adds each as soon as it is complete.
    /// </summary>
    /// <param name="voices">The voices.</param>
    /// <param name="progress">Gets how much of all of them is done, from 0 to 1.</param>
    /// <param name="cancellation">Ends it. The voices that are complete stay.</param>
    /// <returns>How many could be added. If it is not all of them, the disk is the reason.</returns>
    /// <exception cref="FetchException">One could not be downloaded. Those before it stay, and what is there of it is used by the next try.</exception>
    /// <exception cref="OperationCanceledException">It was ended.</exception>
    public async Task<int> AddAsync(ImmutableArray<CatalogVoice> voices, IProgress<double>? progress, CancellationToken cancellation)
    {
        var total = (double)Math.Max(1, voices.Sum(voice => voice.Bytes));
        var (before, added) = (0L, 0);
        try
        {
            foreach (var voice in voices)
            {
                var model = await FetchAsync(voice.Model);
                var index = await FetchAsync(voice.Index);
                added += await changer.AddAsync(
                    [
                        new(voice.Name, model, index, VoiceTuning.Default)
                        {
                            Origin = string.Format(CultureInfo.InvariantCulture, catalog.Origin, voice.Speaker),
                            License = catalog.License,
                            Bytes = voice.Bytes,
                        },
                    ],
                    progress: null,
                    cancellation);
                cancellation.ThrowIfCancellationRequested();
                TryDelete(() => File.Delete(model));
                TryDelete(() => File.Delete(index));
            }
        }
        catch (FetchException exception)
        {
            log($"A voice could not be downloaded: {exception.Message}");
            throw;
        }

        return added;

        async Task<string> FetchAsync(RemoteFile file)
        {
            var path = Path.Combine(folder, file.Sha256 + Extension);
            var start = before;
            await Task.Run(
                async () =>
                {
                    try
                    {
                        Directory.CreateDirectory(folder);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        throw FetchException.FromDisk(exception);
                    }

                    await fetcher.FetchAsync(file, path, bytes => progress?.Report((start + bytes) / total), cancellation).ConfigureAwait(false);
                },
                cancellation);
            before += file.Size;
            return path;
        }
    }

    // What cannot be deleted now is deleted at the next start.
    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
