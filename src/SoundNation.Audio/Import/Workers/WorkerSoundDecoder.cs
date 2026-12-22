using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// Decodes sound files like <see cref="SoundFileDecoder"/>, but has another process read them. A file that crashes its
/// decoder, hangs it or takes it over costs no more than that file.
/// </summary>
/// <remarks>
/// The samples are collected and measured here, and the process sends them block by block. It never learns what a file is
/// called or where it is.
/// </remarks>
/// <param name="pool">The processes.</param>
public sealed class WorkerSoundDecoder(WorkerPool pool)
{
    /// <summary>
    /// Decodes a file; see <see cref="SoundFileDecoder.Decode"/>. It reports no progress but the end.
    /// </summary>
    /// <param name="file">The file, a <see cref="FileStream"/>.</param>
    /// <param name="fileName">The file's name or path, used only to warn when its extension does not fit the contents.</param>
    /// <param name="options">How to decode, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Stops the decoding at once.</param>
    /// <returns>The decoded sound.</returns>
    /// <exception cref="SoundDecodeException">The file cannot be decoded; the message says why.</exception>
    /// <exception cref="OperationCanceledException">The decoding was cancelled.</exception>
    /// <exception cref="IOException">The file could not be read, or no process could be started.</exception>
    /// <exception cref="OutOfMemoryException">The file needs more memory than there is.</exception>
    public DecodedSound Decode(Stream file, string? fileName, SoundDecodeOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (file is not FileStream { SafeFileHandle: var handle })
        {
            throw new ArgumentException("Only a file can be shared with another process.", nameof(file));
        }

        options ??= new SoundDecodeOptions();
        try
        {
            var (samples, source) = pool.Run(worker => Decode(worker, handle, options), cancellationToken);
            return SoundFileDecoder.Finish(samples, source, fileName, options, cancellationToken);
        }
        catch (WorkerFailedException exception)
        {
            throw DecodeMessages.Damaged($"The process that decodes files {exception.Message}.", exception);
        }
    }

    private static (MemorySink Samples, SoundFileDecoder.SourceInfo Source) Decode(Worker worker, SafeFileHandle file, SoundDecodeOptions options)
    {
        var samples = SoundFileDecoder.NewSink(options);
        worker.Send(MessageKind.DecodeSound, WorkerProtocol.ForSound(worker.Share(file), options.MaxDuration));

        var room = (long)AudioEngineFormat.ToFrames(options.MaxDuration) * AudioEngineFormat.ChannelCount;
        var isEmpty = true;
        var buffer = new float[WorkerProtocol.MaxSamples];
        MessageKind kind;
        int length;
        while ((kind = worker.ReadHeader(out length)) == MessageKind.Samples)
        {
            // The process has the same limit, so one that goes beyond it is not to be trusted.
            var block = buffer.AsSpan(0, length / sizeof(float));
            room -= block.Length;
            if (length % (AudioEngineFormat.ChannelCount * sizeof(float)) != 0 || room < 0)
            {
                throw WorkerFailedException.BadAnswer();
            }

            worker.ReadContent(MemoryMarshal.AsBytes(block));
            Correct(block);
            samples.Write(block);
            isEmpty = false;
        }

        if (kind is not (MessageKind.SoundEnd or MessageKind.Refused or MessageKind.FileError or MessageKind.NoMemory))
        {
            throw WorkerFailedException.BadAnswer();
        }

        var content = worker.ReadContent(length);
        switch (kind)
        {
            case MessageKind.SoundEnd when !isEmpty:
                var source = WorkerProtocol.ReadSoundEnd(content);
                worker.Finish();
                return (samples, source);
            case MessageKind.Refused:
                worker.Finish();
                throw WorkerProtocol.ReadRefused(content, options.MaxDuration);
            case MessageKind.FileError:
                worker.Finish();
                throw new IOException("The file could not be read.", BitConverter.ToInt32(content));
            case MessageKind.NoMemory:
                // Not used again: what it still holds may be the reason.
                throw new InsufficientMemoryException();
            default:
                throw WorkerFailedException.BadAnswer();
        }
    }

    // What the decoding does too. Only a process that was taken over sends anything that needs it here.
    private static void Correct(Span<float> samples)
    {
        foreach (ref var sample in samples)
        {
            if (!(Math.Abs(sample) <= StereoSource.MaxSample))
            {
                sample = float.IsFinite(sample) ? Math.Clamp(sample, -StereoSource.MaxSample, StereoSource.MaxSample) : 0;
            }
        }
    }
}
