namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads one file as 32-bit float samples at the file's own rate and channel count.
/// </summary>
/// <remarks>
/// A decoder gets a stream, never a path, and returns samples, never a clip. So it runs just as well in a process of
/// its own: see <see cref="Workers.DecodeWorker"/>.
/// </remarks>
internal interface ISoundDecoder : IDisposable
{
    /// <summary>The sample rate in Hz, as the file states it: not checked.</summary>
    int SampleRate { get; }

    /// <summary>One entry per channel, in the order of the samples: 1 to 8.</summary>
    Speaker[] Speakers { get; }

    /// <summary>The length in frames when the file states it reliably. Never used to allocate memory.</summary>
    long? LengthFrames { get; }

    /// <summary>Whether the file stopped before its sound did. Final once <see cref="Read"/> returned 0.</summary>
    bool EndedEarly { get; }

    /// <summary>Whether more sounds follow the one that was decoded. Final once <see cref="Read"/> returned 0.</summary>
    bool HasMoreStreams { get; }

    /// <summary>The number of frames that were damaged and are silent instead.</summary>
    long DamagedFrames { get; }

    /// <summary>
    /// Reads interleaved samples.
    /// </summary>
    /// <param name="destination">Room for at least one frame.</param>
    /// <returns>The number of whole frames read; 0 only at the end.</returns>
    int Read(Span<float> destination);
}
