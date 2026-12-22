using System.Runtime.ExceptionServices;
using SoundNation.Audio.Import.Decoding;
using SoundNation.Audio.Loudness;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Import;

/// <summary>
/// Decodes sound files into clips the engine can play: detects the format, decodes it, converts it to
/// 48 kHz stereo and measures its loudness.
/// </summary>
/// <remarks>
/// WAV, MP3, Ogg Vorbis, Opus, FLAC and AAC (.m4a and .aac) are supported. Instances hold no state, so
/// one can be used from several threads at once, each with its own stream.
/// </remarks>
public sealed class SoundFileDecoder
{
    /// <summary>
    /// Sounds longer than this get a <see cref="SoundDecodeWarningKind.LongSound"/> warning.
    /// </summary>
    public static readonly TimeSpan LongSound = TimeSpan.FromMinutes(5);

    // Far beyond any use, and well below the largest array.
    private static readonly TimeSpan MaxMaxDuration = TimeSpan.FromHours(5);

    /// <summary>
    /// Decodes a file. This keeps the processor busy and blocks until it is done, so call it on a worker
    /// thread, never on the UI thread or an audio thread.
    /// </summary>
    /// <param name="seekableStream">The file, read from its beginning. It stays open, and its position afterwards is undefined.</param>
    /// <param name="fileName">The file's name or path, used only to warn when its extension does not fit the contents.</param>
    /// <param name="options">How to decode, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Stops the decoding.</param>
    /// <returns>The decoded sound.</returns>
    /// <exception cref="SoundDecodeException">The file cannot be decoded; the message says why.</exception>
    /// <exception cref="OperationCanceledException">The decoding was cancelled.</exception>
    /// <exception cref="IOException">The stream could not be read.</exception>
#pragma warning disable CA1822 // Not static: this is one of two decoders, and the other one, WorkerSoundDecoder, needs an instance.
    public DecodedSound Decode(
        Stream seekableStream,
        string? fileName,
        SoundDecodeOptions? options = null,
        CancellationToken cancellationToken = default)
#pragma warning restore CA1822
    {
        ArgumentNullException.ThrowIfNull(seekableStream);
        if (!seekableStream.CanRead || !seekableStream.CanSeek)
        {
            throw new ArgumentException("The stream must be readable and seekable.", nameof(seekableStream));
        }

        options ??= new SoundDecodeOptions();
        var samples = NewSink(options);
        var source = DecodeTo(samples, seekableStream, options, cancellationToken);
        return Finish(samples, source, fileName, options, cancellationToken);
    }

    /// <summary>
    /// Makes room for the samples of a file.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The maximum duration is not possible.</exception>
    internal static MemorySink NewSink(SoundDecodeOptions options)
    {
        if (options.MaxDuration <= TimeSpan.Zero || options.MaxDuration > MaxMaxDuration)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxDuration, "The maximum duration must be above 0 and at most 5 hours.");
        }

        return new(options.ExpectedFrames is { } expected ? Math.Min(expected, AudioEngineFormat.ToFrames(options.MaxDuration)) : null);
    }

    /// <summary>
    /// Does all that has to do with the file's own bytes. It holds a block of samples at a time, so it can run in a
    /// process with little memory.
    /// </summary>
    /// <param name="sink">Where the samples go.</param>
    /// <param name="file">The file.</param>
    /// <param name="options">How to decode.</param>
    /// <param name="cancellationToken">Stops the decoding.</param>
    /// <returns>What the file is.</returns>
    /// <exception cref="SoundDecodeException">The file cannot be decoded.</exception>
    internal static SourceInfo DecodeTo(IStereoFrameSink sink, Stream file, SoundDecodeOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var format = SoundFormatDetector.Detect(file);
        if (format.Decoder == SoundDecoderKind.None)
        {
            throw DecodeMessages.Create(format.Refusal);
        }

        SourceInfo info;
        using var source = new SourceStream(file, format.AudioOffset, cancellationToken)
        {
            Patch = MediaFoundationDecoder.HeaderPatch(format),
        };
        try
        {
            using var decoder = Open(source, format);
            var warnings = SoundConverter.Convert(
                decoder,
                sink,
                options.MaxDuration,
                ProgressReporter(options, decoder, source),
                cancellationToken);
            info = new(format, decoder.SampleRate, decoder.Speakers.Length, warnings);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ThrowIfInterrupted(source, cancellationToken);
            if (exception is SoundDecodeException)
            {
                throw;
            }

            // The managed decoders answer damaged data with exceptions of many types.
            throw DecodeMessages.Damaged(exception);
        }

        // A decoder can also take a failed read for the end of the file.
        ThrowIfInterrupted(source, cancellationToken);
        return info;
    }

    /// <summary>
    /// Makes the sound out of its samples: measures it and adds the warnings that need no look at the file.
    /// </summary>
    internal static DecodedSound Finish(MemorySink samples, SourceInfo source, string? fileName, SoundDecodeOptions options, CancellationToken cancellationToken)
    {
        var warnings = new List<SoundDecodeWarning>();
        var extension = Path.GetExtension(fileName);
        if (!string.IsNullOrEmpty(extension) && !source.Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            warnings.Add(DecodeMessages.ExtensionMismatch(extension, source.Format.Name));
        }

        warnings.AddRange(source.Warnings);
        var clip = SoundClip.FromOwnedSamples(samples.Finish());
        if (clip.Duration > LongSound)
        {
            warnings.Add(DecodeMessages.LongSound(clip.Duration, (long)clip.Samples.Length * sizeof(float)));
        }

        var analysis = options.Measure ? Analyze(clip, source, cancellationToken) : null;
        options.Progress?.Report(1);
        return new DecodedSound(clip, analysis, warnings);
    }

    private static ISoundDecoder Open(Stream source, DetectedFormat format) => format.Decoder switch
    {
        SoundDecoderKind.Wave => new WavDecoder(source),
        SoundDecoderKind.Opus => new OpusFileDecoder(source),
        SoundDecoderKind.Vorbis => new VorbisFileDecoder(source),
        _ => new MediaFoundationDecoder(source, format),
    };

    private static void ThrowIfInterrupted(SourceStream source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Error is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    // Progress by length when it is known, else by how far the file has been read. At most one report
    // per percent, never going back, and 1 only when everything is done.
    private static Action<long>? ProgressReporter(SoundDecodeOptions options, ISoundDecoder decoder, SourceStream source)
    {
        if (options.Progress is not { } progress)
        {
            return null;
        }

        var total = options.ExpectedFrames ?? (double?)decoder.LengthFrames * AudioEngineFormat.SampleRate / decoder.SampleRate;
        var reported = 0;
        return frames =>
        {
            var fraction = total > 0 ? frames / total.Value : (double)source.Position / source.Length;
            var percent = (int)(Math.Clamp(fraction, 0, 0.99) * 100);
            if (percent > reported)
            {
                reported = percent;
                progress.Report(percent / 100.0);
            }
        };
    }

    private static SoundAnalysis Analyze(SoundClip clip, SourceInfo source, CancellationToken cancellationToken)
    {
        var loudness = LoudnessMeter.Measure(clip.Samples.Span, cancellationToken);
        GC.KeepAlive(clip);
        return new SoundAnalysis
        {
            FrameCount = clip.FrameCount,
            SourceSampleRate = source.SampleRate,
            SourceChannels = source.Channels,
            SourceFormat = source.Format.Name,
            IntegratedLufs = loudness.IntegratedLufs,
            TruePeakDbtp = loudness.TruePeakDbtp,
            AudibleStartFrame = loudness.AudibleStartFrame,
            AudibleEndFrame = loudness.AudibleEndFrame,
        };
    }

    /// <summary>What decoding found out about a file besides its samples.</summary>
    internal sealed record SourceInfo(DetectedFormat Format, int SampleRate, int Channels, List<SoundDecodeWarning> Warnings);
}
