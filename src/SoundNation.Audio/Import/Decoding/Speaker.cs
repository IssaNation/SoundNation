namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Where a source channel plays, as far as the downmix to stereo needs to know.
/// </summary>
internal enum Speaker
{
    FrontLeft,
    FrontRight,

    /// <summary>Any speaker on the left other than the front one: side, rear or front left of center.</summary>
    OtherLeft,

    /// <summary>Any speaker on the right other than the front one.</summary>
    OtherRight,

    /// <summary>Any speaker in the middle: front center, back center or above.</summary>
    Center,

    /// <summary>The subwoofer channel (LFE).</summary>
    LowFrequency,
}
