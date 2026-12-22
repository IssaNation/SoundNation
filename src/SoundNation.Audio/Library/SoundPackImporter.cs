using SoundNation.Core.Library;
using SoundNation.Core.Packs;

namespace SoundNation.Audio.Library;

/// <summary>
/// Imports sound packs: <see cref="PackImport"/> with the decoder of the library's <see cref="SoundCache"/>, and so with
/// the same limits as for any other file.
/// </summary>
public sealed class SoundPackImporter
{
    private readonly SoundLibrary _library;
    private readonly SoundCache _cache;

    /// <summary>
    /// Creates an importer.
    /// </summary>
    /// <param name="library">The library to add to.</param>
    /// <param name="cache">The cache of the same library.</param>
    public SoundPackImporter(SoundLibrary library, SoundCache cache)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(cache);
        _library = library;
        _cache = cache;
    }

    /// <summary>
    /// Adds all sounds of a pack on a new board, or nothing. See <see cref="PackImport.ImportAsync"/>.
    /// </summary>
    /// <param name="pack">The pack. It must stay open until the import has ended.</param>
    /// <param name="redraw">Decodes a picture and writes it again as a PNG file.</param>
    /// <param name="progress">Told how many files are done.</param>
    /// <param name="cancellationToken">Cancels the import, until the library has the sounds.</param>
    /// <returns>The new board.</returns>
    /// <exception cref="PackException">Something in the pack is wrong. Nothing was added.</exception>
    /// <exception cref="IOException">A file could not be read or stored, or the library is read-only.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a folder was denied.</exception>
    public Task<Board> ImportAsync(
        SoundPack pack,
        Func<byte[], CancellationToken, Task<byte[]>> redraw,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => PackImport.ImportAsync(_library, pack, DecodeAsync, redraw, progress, cancellationToken), cancellationToken);

    private async Task<SoundAnalysis> DecodeAsync(SoundMedia media, CancellationToken cancellationToken)
    {
        try
        {
            var load = await _cache.LoadImportedAsync(media, cancellationToken).ConfigureAwait(false);
            return load.Outcome switch
            {
                // What the library has measured already is not measured again.
                SoundLoadOutcome.Loaded => load.Analysis ?? _library.Snapshot.SoundsWithContent(media.Sha256).FirstOrDefault(sound => sound.Analysis is not null)?.Analysis!,
                SoundLoadOutcome.Cancelled => throw new OperationCanceledException(cancellationToken),
                _ => throw new PackException(PackProblem.UnusableSound, load.Outcome.ToString()) { Reason = load.Message },
            };
        }
        finally
        {
            // A pack can hold hours of sound. What fits is decoded again once the sounds are in the library.
            _cache.DropIfUnused(media.Sha256);
        }
    }
}
