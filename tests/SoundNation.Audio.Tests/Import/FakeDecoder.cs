using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Tests.Import;

/// <summary>A decoder that delivers given samples, and optionally fails after them.</summary>
internal sealed class FakeDecoder(float[] samples, int channels = 2, int sampleRate = 48000) : ISoundDecoder
{
    private int _position;

    public int SampleRate => sampleRate;

    public Speaker[] Speakers { get; init; } = SpeakerLayout.Wave(channels);

    public long? LengthFrames { get; init; }

    public bool EndedEarly { get; init; }

    public bool HasMoreStreams { get; init; }

    public long DamagedFrames { get; init; }

    public Exception? ErrorAtEnd { get; init; }

    /// <summary>The most frames one read delivers, to mimic decoders that work in packets.</summary>
    public int MaxFramesPerRead { get; init; } = int.MaxValue;

    public int Read(Span<float> destination)
    {
        var frames = Math.Min(Math.Min(destination.Length, samples.Length - _position) / channels, MaxFramesPerRead);
        if (frames == 0 && ErrorAtEnd is not null)
        {
            throw ErrorAtEnd;
        }

        samples.AsSpan(_position, frames * channels).CopyTo(destination);
        _position += frames * channels;
        return frames;
    }

    public void Dispose()
    {
    }
}
