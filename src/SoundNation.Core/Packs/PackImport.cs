using SoundNation.Core.Library;

namespace SoundNation.Core.Packs;

/// <summary>
/// Adds the sounds of a pack to the library: all of them on a new board, or none.
/// </summary>
/// <remarks>
/// Every file is stored, checked and decoded first. Then one change to the library adds the board and the sounds. Until
/// that change nothing refers to the files, and they are deleted again if the import fails, is cancelled or is
/// interrupted, except those the library had already.
/// </remarks>
public static class PackImport
{
    /// <summary>
    /// Adds the sounds of a pack.
    /// </summary>
    /// <param name="library">The library.</param>
    /// <param name="pack">The pack. It must stay open until the import has ended.</param>
    /// <param name="decode">Decodes a stored file and measures it, within the limits for any import. Throws
    /// <see cref="PackException"/> for one that cannot be used.</param>
    /// <param name="redraw">Decodes a picture of at most 256 x 256 pixels and writes it again as a PNG file. Throws
    /// <see cref="PackException"/> for one that cannot be decoded.</param>
    /// <param name="progress">Told how many of <see cref="CountFiles"/> are done.</param>
    /// <param name="cancellationToken">Cancels the import. It does nothing any more once the library has the sounds.</param>
    /// <returns>The new board.</returns>
    /// <exception cref="PackException">Something in the pack is wrong. Nothing was added.</exception>
    /// <exception cref="IOException">A file could not be read or stored, or the library is read-only
    /// (<see cref="LibraryReadOnlyException"/>). Nothing was added.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a folder was denied. Nothing was added.</exception>
    public static async Task<Board> ImportAsync(
        SoundLibrary library,
        SoundPack pack,
        Func<SoundMedia, CancellationToken, Task<SoundAnalysis>> decode,
        Func<byte[], CancellationToken, Task<byte[]>> redraw,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(decode);
        ArgumentNullException.ThrowIfNull(redraw);

        var media = new List<StoredMedia>();
        var images = new List<StoredImage>();
        try
        {
            var analyses = new Dictionary<string, SoundAnalysis>(StringComparer.Ordinal);
            var duration = TimeSpan.Zero;
            foreach (var sound in pack.Sounds.DistinctBy(sound => sound.Media!.FileName))
            {
                media.Add(await StoreAsync(library, pack, sound, cancellationToken).ConfigureAwait(false));

                // The same content can be there under two extensions. How it is decoded does not depend on them.
                if (!analyses.ContainsKey(sound.Media!.Sha256))
                {
                    var analysis = await DecodeAsync(decode, sound, cancellationToken).ConfigureAwait(false);
                    analyses.Add(sound.Media.Sha256, analysis);
                    duration += analysis.Duration;
                    if (duration > pack.MaxDuration)
                    {
                        throw new PackException(PackProblem.TooLong, "The sounds are too long.");
                    }
                }

                progress?.Report(media.Count);
            }

            var pictures = new Dictionary<string, SoundImage>(StringComparer.Ordinal);
            foreach (var image in pack.Sounds.Select(sound => sound.Image).OfType<SoundImage>().DistinctBy(image => image.Sha256))
            {
                // Written again, so that only the pixels get into the library.
                var content = await pack.ReadImageAsync(image, cancellationToken).ConfigureAwait(false);
                images.Add(await library.Images.StoreAsync(await redraw(content, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false));
                pictures.Add(image.Sha256, images[^1].Image);
                progress?.Report(media.Count + images.Count);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var sounds = pack.Sounds.Select(sound => sound with
            {
                Analysis = analyses[sound.Media!.Sha256],
                Image = sound.Image is null ? null : pictures[sound.Image.Sha256],
            });
            return library.AddBoardWithSounds(pack.Name, sounds, media, images)
                ?? throw new PackException(PackProblem.LibraryFull, "The library file would become too large.");
        }
        finally
        {
            // Files that the library uses now stay.
            media.ForEach(file => file.Dispose());
            images.ForEach(image => image.Dispose());
        }
    }

    /// <summary>
    /// Gets how many files an import of this pack stores: each sound file and each picture once.
    /// </summary>
    /// <param name="pack">The pack.</param>
    /// <returns>The number of files.</returns>
    public static int CountFiles(SoundPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return pack.Sounds.DistinctBy(sound => sound.Media!.FileName).Count()
            + pack.Sounds.Select(sound => sound.Image?.Sha256).OfType<string>().Distinct().Count();
    }

    private static async Task<StoredMedia> StoreAsync(SoundLibrary library, SoundPack pack, Sound sound, CancellationToken cancellationToken)
    {
        var source = pack.OpenMedia(sound.Media!);
        await using (source.ConfigureAwait(false))
        {
            return await library.Media.StoreAsync(source, sound.Media!, () => SoundPack.Damaged("A sound has the wrong content."), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<SoundAnalysis> DecodeAsync(Func<SoundMedia, CancellationToken, Task<SoundAnalysis>> decode, Sound sound, CancellationToken cancellationToken)
    {
        try
        {
            var analysis = await decode(sound.Media!, cancellationToken).ConfigureAwait(false);
            return LibraryRepair.Repair(analysis) ?? throw new PackException(PackProblem.UnusableSound, "A sound has no usable measurements.");
        }
        catch (PackException exception) when (exception.SoundName is null)
        {
            throw new PackException(exception.Problem, "A sound cannot be decoded.", exception) { SoundName = sound.Name, Reason = exception.Reason };
        }
    }
}
