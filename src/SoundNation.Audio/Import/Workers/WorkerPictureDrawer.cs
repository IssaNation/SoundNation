namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// Has another process draw pictures small, as <see cref="WorkerSoundDecoder"/> does for sounds. What the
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
    /// <returns>The picture, whose size was checked. Without one, the code that says why, or
    /// <see langword="null"/> if the picture made two processes fail.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    /// <exception cref="IOException">No process could be started.</exception>
    public (byte? Problem, DrawnPicture? Picture) Draw(byte[] file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(file.Length, MaxFileBytes, nameof(file));

        try
        {
            return pool.Run(
                worker =>
                {
                    worker.Send(MessageKind.DrawPicture, file);
                    var kind = worker.ReadHeader(out var length);
                    if (kind is not (MessageKind.Picture or MessageKind.PictureRefused))
                    {
                        throw WorkerFailedException.BadAnswer();
                    }

                    var content = worker.ReadContent(length);
                    (byte?, DrawnPicture?) answer = kind == MessageKind.Picture ? (null, WorkerProtocol.ReadPicture(content)) : (content[0], null);
                    worker.Finish();
                    return answer;
                },
                cancellationToken);
        }
        catch (WorkerFailedException)
        {
            return (null, null);
        }
    }
}
