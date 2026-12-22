namespace SoundNation.Core.Mixer;

/// <summary>
/// A fader with its mute. The level stays what it was while muted.
/// </summary>
/// <param name="Percent">The level, 0 to 100.</param>
/// <param name="IsMuted">Whether it is muted.</param>
public readonly record struct MixLevel(int Percent, bool IsMuted)
{
    /// <summary>The level that changes nothing.</summary>
    public static readonly MixLevel Neutral = new(100, IsMuted: false);
}
