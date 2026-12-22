namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// Has another process make small PNG files of pictures, as <see cref="WorkerSoundDecoder"/> does for sounds. What the
/// process does with a picture is up to the app that starts it.
/// </summary>
/// <param name="pool">The processes.</param>
public sealed class WorkerPictureDrawer(WorkerPool pool)
{
    /// <summary>The largest file.</summary>
    public const int MaxFileBytes = WorkerProtocol.MaxPictureBytes;

    /// <summary>
    /// Draws a picture. This blocks until it is done.
    /// </summary>
    /// <param name="file">The picture's file, of at most <see cref="MaxFileBytes"/>.</param>
    /// <param name="cancellationToken">Stops it at once.</param>
    /// <returns>The PNG file, of which only the size was checked. Without one, the code that says why, or
    /// <see langword="null"/> if the picture made two processes fail.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    /// <exception cref="IOException">No process could be started.</exception>
    public (byte? Problem, byte[]? Png) Draw(byte[] file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(file.Length, MaxFileBytes, nameof(file));

        try
        {
            return pool.Run<(byte?, byte[]?)>(
                worker =>
                {
                    worker.Send(MessageKind.DrawPicture, file);
                    var kind = worker.ReadHeader(out var length);
                    if (kind is not (MessageKind.Picture or MessageKind.PictureRefused))
                    {
                        throw WorkerFailedException.BadAnswer();
                    }

                    var content = worker.ReadContent(length);
                    worker.Finish();
                    return kind == MessageKind.Picture ? (null, content) : (content[0], null);
                },
                cancellationToken);
        }
        catch (WorkerFailedException)
        {
            return (null, null);
        }
    }
}
