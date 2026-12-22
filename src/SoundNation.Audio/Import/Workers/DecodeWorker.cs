using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// The work of a process that decodes files for the app, so that a crafted or damaged one can harm nothing but this
/// process. It ends when the app closes its pipe.
/// </summary>
public static class DecodeWorker
{
    /// <summary>The argument that makes the app's program such a process. One of the kinds below follows it.</summary>
    public const string Switch = "--decode-worker";

    /// <summary>A process that only decodes sounds.</summary>
    public const string Sounds = "sounds";

    /// <summary>A process that only draws pictures.</summary>
    public const string Pictures = "pictures";

    /// <summary>
    /// The memory that a process for sounds may use. No real file has been seen to take 50 MB, but the Vorbis decoder has
    /// a limit of its own at 256 MB, with a better answer than an end in the middle.
    /// </summary>
    public const long SoundMemoryBytes = 512L << 20;

    /// <summary>
    /// Does what the app asks for, one thing after the other. Returns when the app has no more.
    /// </summary>
    /// <param name="requests">The pipe from the app.</param>
    /// <param name="answers">The pipe to the app.</param>
    /// <param name="openFile">Opens a file that the app has shared.</param>
    /// <param name="drawPicture">Draws a picture's file small, or returns none and a code that says why not.</param>
    public static void Run(Stream requests, Stream answers, Func<long, Stream> openFile, Func<byte[], (byte Problem, DrawnPicture? Picture)> drawPicture)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(openFile);
        ArgumentNullException.ThrowIfNull(drawPicture);

        try
        {
            WorkerProtocol.Write(answers, MessageKind.Hello, [WorkerProtocol.Version]);
            var header = new byte[WorkerProtocol.HeaderBytes];
            while (requests.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length)
            {
                var content = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1))];
                requests.ReadExactly(content);
                if ((MessageKind)header[0] == MessageKind.DecodeSound)
                {
                    var (file, maxDuration) = WorkerProtocol.ReadForSound(content);
                    DecodeSound(answers, openFile(file), new() { MaxDuration = maxDuration });
                }
                else
                {
                    DrawPicture(answers, content, drawPicture);
                }
            }
        }
        catch (IOException)
        {
            // The app is gone.
        }
    }

    private static void DecodeSound(Stream answers, Stream file, SoundDecodeOptions options)
    {
        using (file)
        {
            try
            {
                var info = SoundFileDecoder.DecodeTo(new SampleSender(answers), file, options, CancellationToken.None);
                WorkerProtocol.Write(answers, MessageKind.SoundEnd, WorkerProtocol.ForSoundEnd(info));
            }
            catch (SoundDecodeException exception)
            {
                WorkerProtocol.Write(answers, MessageKind.Refused, WorkerProtocol.ForRefused(exception));
            }
            catch (OutOfMemoryException)
            {
                WorkerProtocol.Write(answers, MessageKind.NoMemory, []);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                WorkerProtocol.Write(answers, MessageKind.FileError, BitConverter.GetBytes(exception.HResult));
            }
        }
    }

    private static void DrawPicture(Stream answers, byte[] file, Func<byte[], (byte Problem, DrawnPicture? Picture)> drawPicture)
    {
        var (problem, picture) = drawPicture(file);
        if (picture is null)
        {
            WorkerProtocol.Write(answers, MessageKind.PictureRefused, [problem]);
        }
        else
        {
            WorkerProtocol.Write(answers, MessageKind.Picture, WorkerProtocol.ForPicture(picture));
        }
    }

    // Sends each block in one piece with its header: that wakes the app once instead of twice.
    private sealed class SampleSender(Stream answers) : IStereoFrameSink
    {
        private readonly byte[] _message = new byte[WorkerProtocol.HeaderBytes + (WorkerProtocol.MaxSamples * sizeof(float))];

        public void Write(ReadOnlySpan<float> interleavedStereo)
        {
            while (interleavedStereo.Length > 0)
            {
                var block = interleavedStereo[..Math.Min(interleavedStereo.Length, WorkerProtocol.MaxSamples)];
                var bytes = MemoryMarshal.AsBytes(block);
                WorkerProtocol.WriteHeader(_message, MessageKind.Samples, bytes.Length);
                bytes.CopyTo(_message.AsSpan(WorkerProtocol.HeaderBytes));
                answers.Write(_message, 0, WorkerProtocol.HeaderBytes + bytes.Length);
                interleavedStereo = interleavedStereo[block.Length..];
            }
        }
    }
}
