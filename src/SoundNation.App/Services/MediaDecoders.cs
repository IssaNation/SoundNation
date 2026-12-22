using SoundNation.App.Editor;
using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Workers;
using SoundNation.Audio.Library;
using SoundNation.Core.Localization;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.App.Services;

/// <summary>
/// What reads sound files and pictures that can come from anywhere.
/// </summary>
/// <remarks>The app has other processes do it, with <see cref="InWorkers"/>, and never does it itself.</remarks>
internal sealed class MediaDecoders : IDisposable
{
    // The largest picture with 16 bits per colour, saved to appear in steps, took 872 MB. A usual one takes a tenth.
    private const long PictureMemoryBytes = 1536L << 20;

    // Drawing takes a second at most. The rest is for a slow PC on which a game leaves little time.
    private static readonly TimeSpan PictureTimeLimit = TimeSpan.FromMinutes(1);

    private readonly WorkerPool[] _pools;

    private MediaDecoders(SoundCache.DecodeFile decodeSound, Func<byte[], CancellationToken, DrawnPicture> drawPicture, params WorkerPool[] pools)
    {
        DecodeSound = decodeSound;
        DrawPicture = drawPicture;
        _pools = pools;
    }

    /// <summary>Gets what decodes a sound file.</summary>
    public SoundCache.DecodeFile DecodeSound { get; }

    /// <summary>
    /// Gets what draws a picture's file small. It blocks until that is done, and throws a <see cref="PictureException"/>
    /// if it cannot be.
    /// </summary>
    public Func<byte[], CancellationToken, DrawnPicture> DrawPicture { get; }

    /// <summary>
    /// Makes decoders that do the work in this process. Only for tests with files of their own.
    /// </summary>
    /// <param name="decodeSound">What decodes sounds instead, for a test that has to say when it is done.</param>
    public static MediaDecoders InThisProcess(SoundCache.DecodeFile? decodeSound = null) => new(
        decodeSound ?? new SoundFileDecoder().Decode,
        (file, _) =>
        {
            var (problem, picture) = PictureDrawing.Draw(file);
            return picture ?? throw Refuse(problem);
        });

    /// <summary>
    /// Makes decoders that have other processes do the work. Those start when they are needed, and end when they have
    /// nothing to do, or with <see cref="Dispose"/>.
    /// </summary>
    /// <param name="program">The path of this program, which the processes run too.</param>
    /// <param name="log">Records an event.</param>
    public static MediaDecoders InWorkers(string program, Action<string> log)
    {
        // Apart from each other, so that a process that decodes sounds never loads what draws pictures.
        var sounds = new WorkerPool(Start(DecodeWorker.Sounds, DecodeWorker.SoundMemoryBytes), log);
        var pictures = new WorkerPool(Start(DecodeWorker.Pictures, PictureMemoryBytes), log);
        var drawer = new WorkerPictureDrawer(pictures);
        return new(new WorkerSoundDecoder(sounds).Decode, (file, cancellationToken) => Draw(drawer, file, log, cancellationToken), sounds, pictures);

        Func<bool, WorkerProcess> Start(string kind, long memoryBytes) => readsNothing =>
            WorkerProcess.Start(program, $"{DecodeWorker.Switch} {kind}", memoryBytes, readsNothing);
    }

    /// <summary>
    /// Ends the processes, and waits the moment until they are gone.
    /// </summary>
    public void Dispose() => Array.ForEach(_pools, pool => pool.Dispose());

    private static DrawnPicture Draw(WorkerPictureDrawer drawer, byte[] file, Action<string> log, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(PictureTimeLimit);
        try
        {
            var (problem, picture) = drawer.Draw(file, limit.Token);
            return picture ?? throw Refuse((PictureProblem?)problem ?? PictureProblem.Damaged);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            log("Drawing a picture took too long and was given up.");
            throw Refuse(PictureProblem.Damaged);
        }
        catch (IOException exception)
        {
            throw new PictureException(Texts.Picture_Unreadable, exception);
        }
    }

    private static PictureException Refuse(PictureProblem problem) => new(problem switch
    {
        PictureProblem.NotAPicture => Texts.Picture_NotAPicture,
        PictureProblem.TooManyPixels => Texts.Picture_TooManyPixels,
        PictureProblem.NoMemory => Texts.Picture_NoMemory,
        _ => Texts.Picture_Damaged,
    });
}
