using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Turns a decoder's output into the engine format, 48 kHz stereo, and writes it to a sink.
/// </summary>
internal static class SoundConverter
{
    public const int MinSampleRate = 8_000;
    public const int MaxSampleRate = 384_000;

    private const int BlockLength = 16 * 1024;

    // A file with more of its sound missing than this is reported as damaged, not patched up.
    private const double MaxDamagedShare = 0.1;

    /// <summary>
    /// Converts everything the decoder delivers.
    /// </summary>
    /// <param name="decoder">The decoder.</param>
    /// <param name="sink">Where the converted sound goes.</param>
    /// <param name="maxDuration">The longest sound accepted.</param>
    /// <param name="progress">Called with the number of 48 kHz frames written so far, if not null.</param>
    /// <param name="cancellationToken">Stops the conversion.</param>
    /// <returns>What the user should know about the result.</returns>
    /// <exception cref="SoundDecodeException">The sound is too long, too damaged, empty or in a variant that is not supported.</exception>
    public static List<SoundDecodeWarning> Convert(
        ISoundDecoder decoder,
        IStereoFrameSink sink,
        TimeSpan maxDuration,
        Action<long>? progress,
        CancellationToken cancellationToken)
    {
        var sampleRate = decoder.SampleRate;
        if (sampleRate is < MinSampleRate or > MaxSampleRate)
        {
            throw DecodeMessages.UnsupportedSampleRate(sampleRate);
        }

        if (decoder.LengthFrames is { } length && length > maxDuration.TotalSeconds * sampleRate)
        {
            throw DecodeMessages.TooLong(TimeSpan.FromSeconds(length / sampleRate), maxDuration);
        }

        var source = new StereoSource(decoder);
        ISampleProvider converted = sampleRate == AudioEngineFormat.SampleRate
            ? source
            : new WdlResamplingSampleProvider(source, AudioEngineFormat.SampleRate, WdlResamplerQuality.Sinc64);

        long maxFrames = AudioEngineFormat.ToFrames(maxDuration);
        long written = 0;
        var block = new float[BlockLength];
        int count;
        while ((count = converted.Read(block)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            written += count / AudioEngineFormat.ChannelCount;
            if (written > maxFrames)
            {
                throw DecodeMessages.TooLong(null, maxDuration);
            }

            sink.Write(block.AsSpan(0, count));
            progress?.Invoke(written);
        }

        return Judge(decoder, source, written);
    }

    private static List<SoundDecodeWarning> Judge(ISoundDecoder decoder, StereoSource source, long written)
    {
        if (written == 0)
        {
            throw decoder.EndedEarly ? DecodeMessages.Damaged("The file ends before its sound starts.") : DecodeMessages.NoAudio();
        }

        if (decoder.DamagedFrames > source.FramesRead * MaxDamagedShare)
        {
            throw DecodeMessages.Damaged($"{decoder.DamagedFrames} of {source.FramesRead} frames could not be decoded.");
        }

        var warnings = new List<SoundDecodeWarning>();
        if (decoder.EndedEarly || source.DecoderError is not null)
        {
            warnings.Add(DecodeMessages.EndedEarly());
        }

        if (decoder.DamagedFrames > 0)
        {
            warnings.Add(DecodeMessages.DamagedPartsReplaced(TimeSpan.FromSeconds((double)decoder.DamagedFrames / decoder.SampleRate)));
        }

        if (decoder.HasMoreStreams)
        {
            warnings.Add(DecodeMessages.OnlyFirstStream());
        }

        if (source.CorrectedSamples > 0)
        {
            warnings.Add(DecodeMessages.SamplesCorrected(source.CorrectedSamples));
        }

        return warnings;
    }
}
