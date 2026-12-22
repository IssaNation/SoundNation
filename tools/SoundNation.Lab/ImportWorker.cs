using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Workers;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.Lab;

/// <summary>
/// Decodes with a process of a given SoundNation program, as the app does, and tells how much memory that took.
/// </summary>
internal sealed class ImportWorker : IDisposable
{
    private readonly WorkerPool _pool;
    private readonly WorkerSoundDecoder _decoder;
    private WorkerProcess? _process;

    public ImportWorker(string program, Action<string> log)
    {
        _pool = new(
            readsNothing =>
            {
                CanRead = !readsNothing;
                return _process = WorkerProcess.Start(program, $"{DecodeWorker.Switch} {DecodeWorker.Sounds}", DecodeWorker.SoundMemoryBytes, readsNothing);
            },
            log);
        _decoder = new(_pool);
    }

    /// <summary>Gets a value indicating whether the process only started so that it can read the user's files. Then
    /// files are still decoded, but a fence is missing.</summary>
    public bool CanRead { get; private set; }

    /// <summary>Gets the most memory that the process used, or <see langword="null"/> if it is gone or never started.</summary>
    public long? PeakMemoryBytes
    {
        get
        {
            try
            {
                return _process?.PeakMemoryBytes;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }
        }
    }

    public DecodedSound Decode(Stream file, string? fileName, SoundDecodeOptions? options, CancellationToken cancellationToken) =>
        _decoder.Decode(file, fileName, options, cancellationToken);

    public void Dispose() => _pool.Dispose();
}
