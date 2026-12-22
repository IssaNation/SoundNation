using SoundNation.App.Services;
using SoundNation.Audio.Import.Workers;
using SoundNation.Core.Localization;

namespace SoundNation.App.Editor;

/// <summary>
/// Turns any picture the user picks into a small PNG file for the library.
/// </summary>
/// <remarks>
/// <para>The file can come from anywhere, so this process only reads its bytes, and another one draws it: see
/// <see cref="MediaDecoders"/>. All work is done on the thread pool, one
/// picture at a time, because a large one takes a few hundred megabytes while it is decoded.</para>
/// <para>The PNG has only the pixels: nothing else that was in the file, such as where a photo was taken.</para>
/// </remarks>
/// <param name="draw">Draws a picture; see <see cref="MediaDecoders.DrawPicture"/>.</param>
internal sealed class PictureMaker(Func<byte[], CancellationToken, DrawnPicture> draw)
{
    /// <summary>The largest file that is read.</summary>
    public const int MaxFileBytes = WorkerPictureDrawer.MaxFileBytes;

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>
    /// Makes the PNG file.
    /// </summary>
    /// <param name="open">Opens the picture's file. Called on the thread pool.</param>
    /// <param name="cancellationToken">Stops waiting at once, also for a file that does not answer.</param>
    /// <returns>The content of a PNG file of at most <see cref="PictureDrawing.MaxPixels"/> a side, in the picture's proportions.
    /// A smaller picture keeps its size, and an animated one gives its first frame.</returns>
    /// <exception cref="PictureException">The picture cannot be used.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public Task<byte[]> MakeAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        return Task.Run(() => MakeCoreAsync(open, cancellationToken), cancellationToken).WaitAsync(cancellationToken);
    }

    private async Task<byte[]> MakeCoreAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        var file = await ReadAsync(open, cancellationToken).ConfigureAwait(false);
        await OneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The file to store is made here, so nothing in it comes from the process that drew but colours.
            return PictureDrawing.ToPng(draw(file, cancellationToken));
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private static async Task<byte[]> ReadAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await open().ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                // Counted while reading: a length that is asked for can be wrong or change.
                using var content = new MemoryStream();
                var buffer = new byte[128 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (content.Length + read > MaxFileBytes)
                    {
                        throw new PictureException(Texts.Picture_FileTooLarge);
                    }

                    content.Write(buffer, 0, read);
                }

                return content.ToArray();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new PictureException(Texts.Picture_Unreadable, exception);
        }
    }
}
