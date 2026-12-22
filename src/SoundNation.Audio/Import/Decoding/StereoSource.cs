using NAudio.Wave;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Presents a decoder as stereo at the file's own rate: mixes the channels down, corrects samples that
/// would harm the engine, and keeps what was decoded when the decoder fails part way.
/// </summary>
internal sealed class StereoSource : ISampleProvider
{
    // +24 dBFS. Nothing real is louder; without a bound, a crafted float file could overflow the mix.
    internal const float MaxSample = 16f;

    private const int BlockFrames = 4096;

    private readonly ISoundDecoder _decoder;
    private readonly (float Left, float Right)[] _gains;
    private readonly float[] _block;
    private bool _ended;

    public StereoSource(ISoundDecoder decoder)
    {
        _decoder = decoder;
        _gains = SpeakerLayout.StereoGains(decoder.Speakers);
        _block = new float[BlockFrames * _gains.Length];
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(decoder.SampleRate, AudioEngineFormat.ChannelCount);
    }

    public WaveFormat WaveFormat { get; }

    /// <summary>The number of frames read from the decoder.</summary>
    public long FramesRead { get; private set; }

    /// <summary>The number of samples that were not numbers or were out of range.</summary>
    public long CorrectedSamples { get; private set; }

    /// <summary>What stopped the decoder after it had delivered some sound.</summary>
    public Exception? DecoderError { get; private set; }

    // Fills the whole buffer until the end: the resampler takes a short read for the end.
    public int Read(Span<float> buffer)
    {
        var channels = _gains.Length;
        var written = 0;
        while (!_ended && buffer.Length - written >= AudioEngineFormat.ChannelCount)
        {
            var wanted = Math.Min(BlockFrames, (buffer.Length - written) / AudioEngineFormat.ChannelCount);
            var frames = ReadDecoder(_block.AsSpan(0, wanted * channels));
            _ended = frames == 0;
            FramesRead += frames;
            for (var frame = 0; frame < frames; frame++)
            {
                float left = 0, right = 0;
                for (var channel = 0; channel < channels; channel++)
                {
                    var sample = _block[(frame * channels) + channel];
                    var gain = _gains[channel];

                    // A gain of 0 must drop the channel even if it holds infinity: that times 0 is not a number.
                    left += gain.Left == 0 ? 0 : gain.Left * sample;
                    right += gain.Right == 0 ? 0 : gain.Right * sample;
                }

                buffer[written++] = Correct(left);
                buffer[written++] = Correct(right);
            }
        }

        return written;
    }

    private int ReadDecoder(Span<float> block)
    {
        try
        {
            return _decoder.Read(block);
        }
        catch (Exception exception) when (exception is not SoundDecodeException && FramesRead > 0)
        {
            DecoderError = exception;
            return 0;
        }
    }

    private float Correct(float sample)
    {
        if (Math.Abs(sample) <= MaxSample)
        {
            return sample;
        }

        CorrectedSamples++;
        return float.IsFinite(sample) ? Math.Clamp(sample, -MaxSample, MaxSample) : 0;
    }
}
