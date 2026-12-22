using System.Security.Cryptography;

namespace SoundNation.Core.Library;

/// <summary>
/// The library's folder of pictures for sounds: small PNG files, each named by the SHA-256 of its content.
/// </summary>
/// <remarks>
/// Get it from <see cref="SoundLibrary.Images"/>. All members can be called from any thread. The store does
/// not decode pictures: whoever stores one scales it down and encodes it first.
/// </remarks>
public sealed class ImageStore
{
    /// <summary>The largest file that is stored or read. A picture of 256 x 256 pixels takes far less.</summary>
    public const int MaxBytes = 1024 * 1024;

    internal const string Extension = ".png";

    private readonly ContentFolder _folder;
    private readonly Func<SoundImage, bool> _stored;

    /// <param name="folder">The picture folder.</param>
    /// <param name="stored">Called when a verified file is in place. Returns whether a sound uses it already.</param>
    internal ImageStore(ContentFolder folder, Func<SoundImage, bool> stored)
    {
        _folder = folder;
        _stored = stored;
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Stores a picture.
    /// </summary>
    /// <param name="png">The content of a PNG file.</param>
    /// <param name="cancellationToken">Cancels storing; nothing is left behind.</param>
    /// <returns>The stored picture. Dispose it after giving it to a sound, or to give it up.</returns>
    /// <exception cref="ArgumentException">This is no PNG file, or one larger than <see cref="MaxBytes"/>.</exception>
    /// <exception cref="IOException">The picture could not be stored, or the library is read-only
    /// (<see cref="LibraryReadOnlyException"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the folder was denied.</exception>
    public async Task<StoredImage> StoreAsync(byte[] png, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (png.Length > MaxBytes || !png.AsSpan().StartsWith(PngSignature))
        {
            throw new ArgumentException("Only small PNG pictures can be stored.", nameof(png));
        }

        var source = new MemoryStream(png, writable: false);
        await using (source.ConfigureAwait(false))
        {
            var (image, _) = await _folder.StoreAsync(source, Describe, _stored, cancellationToken).ConfigureAwait(false);
            return new StoredImage(this, image);
        }

        static (SoundImage Image, string FileName) Describe(string hash, long length)
        {
            var image = new SoundImage { Sha256 = hash };
            return (image, image.FileName);
        }
    }

    /// <summary>
    /// Reads a picture and checks it against its name.
    /// </summary>
    /// <param name="image">The picture.</param>
    /// <param name="cancellationToken">Cancels reading.</param>
    /// <returns>The content of the PNG file, or <see langword="null"/> if it is missing, damaged or cannot
    /// be read. The sound is then shown without its picture.</returns>
    public async Task<byte[]?> ReadAsync(SoundImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!image.IsValid)
        {
            return null;
        }

        try
        {
            var stream = ContentFolder.OpenRead(_folder.PathOf(image.FileName), FileShare.Read | FileShare.Delete);
            await using (stream.ConfigureAwait(false))
            {
                if (stream.Length > MaxBytes)
                {
                    return null;
                }

                var content = new byte[stream.Length];
                await stream.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
                return Convert.ToHexStringLower(SHA256.HashData(content)) == image.Sha256 ? content : null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes the pictures nothing refers to, and what was left when storing one was interrupted.
    /// </summary>
    /// <param name="usedHashes">The content that must stay, or <see langword="null"/> to keep every picture.</param>
    /// <returns>How many pictures were deleted.</returns>
    internal int Sweep(HashSet<string>? usedHashes) => _folder.Sweep(usedHashes is null ? null : name =>
    {
        // Only names this program gives are touched.
        var hash = Path.GetFileNameWithoutExtension(name);
        return name == hash + Extension && ContentFolder.IsHash(hash) && !usedHashes.Contains(hash);
    });

    internal bool TryKeep(SoundImage image) => _folder.TryKeep(image.FileName);

    internal void Release(SoundImage image) => _folder.Release(image.FileName);
}
