using System.Numerics;
using static SoundNation.Audio.Import.Decoding.Speaker;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// The channel orders files use, and the gains that mix them down to stereo.
/// </summary>
internal static class SpeakerLayout
{
    // ITU-R BS.775: center and surround channels go into the stereo mix at -3 dB; LFE is left out.
    private const float MinusThreeDb = 0.70710678f;

    // The speakers of a WAVE channel mask, from its lowest bit up.
    private static readonly Speaker[] MaskOrder =
    [
        FrontLeft, FrontRight, Center, LowFrequency,
        OtherLeft, OtherRight, // back
        OtherLeft, OtherRight, // front left and right of center
        Center, // back center
        OtherLeft, OtherRight, // side
        Center, // top center
        OtherLeft, Center, OtherRight, // top front
        OtherLeft, Center, OtherRight, // top back
    ];

    /// <summary>
    /// The channel order of WAV files and of Media Foundation: by the channel mask, or the usual
    /// layout for the channel count when the mask is missing or does not fit.
    /// </summary>
    public static Speaker[] Wave(int channels, uint mask = 0)
    {
        if (BitOperations.PopCount(mask) != channels || mask >= 1u << MaskOrder.Length)
        {
            mask = channels switch
            {
                1 => 0x4, // center
                2 => 0x3, // left, right
                3 => 0x7, // left, right, center
                4 => 0x33, // front and back pairs
                5 => 0x37, // the same with a center
                6 => 0x3F, // 5.1
                7 => 0x70F, // 6.1: 5.1 with side speakers and a back center
                8 => 0x63F, // 7.1: 5.1 with side speakers
                _ => throw new ArgumentOutOfRangeException(nameof(channels)),
            };
        }

        return [.. MaskOrder.Where((_, bit) => (mask & (1u << bit)) != 0)];
    }

    /// <summary>The channel order of Vorbis, and of Opus with mapping family 1.</summary>
    public static Speaker[] Vorbis(int channels) => channels switch
    {
        1 => [Center],
        2 => [FrontLeft, FrontRight],
        3 => [FrontLeft, Center, FrontRight],
        4 => [FrontLeft, FrontRight, OtherLeft, OtherRight],
        5 => [FrontLeft, Center, FrontRight, OtherLeft, OtherRight],
        6 => [FrontLeft, Center, FrontRight, OtherLeft, OtherRight, LowFrequency],
        7 => [FrontLeft, Center, FrontRight, OtherLeft, OtherRight, Center, LowFrequency],
        8 => [FrontLeft, Center, FrontRight, OtherLeft, OtherRight, OtherLeft, OtherRight, LowFrequency],
        _ => throw new ArgumentOutOfRangeException(nameof(channels)),
    };

    /// <summary>
    /// The gain of each channel in the left and the right output. Mono plays at full level on both
    /// sides, and two channels stay as they are.
    /// </summary>
    public static (float Left, float Right)[] StereoGains(Speaker[] speakers) => speakers.Length switch
    {
        1 => [(1, 1)],
        2 => [(1, 0), (0, 1)],
        _ => [.. speakers.Select(speaker => speaker switch
        {
            FrontLeft => (1f, 0f),
            FrontRight => (0f, 1f),
            OtherLeft => (MinusThreeDb, 0f),
            OtherRight => (0f, MinusThreeDb),
            Center => (MinusThreeDb, MinusThreeDb),
            _ => (0f, 0f),
        })],
    };
}
