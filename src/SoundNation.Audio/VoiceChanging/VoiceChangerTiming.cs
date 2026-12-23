namespace SoundNation.Audio.VoiceChanging;

/// <summary>
/// How a <see cref="VoiceChanger"/> cuts the voice into pieces. All lengths are in blocks of 10 ms.
/// </summary>
/// <param name="Piece">How long a piece is, up to 50. Shorter ones take more of the graphics card, and sound worse.</param>
/// <param name="Crossfade">How much of what comes next is known at the end of a piece. All that is said is heard this much
/// later, and up to 10 ms more.</param>
/// <param name="History">How much of what was said before is looked at again with each piece.</param>
/// <param name="Allowance">How long the engine may take for a piece.</param>
public sealed record VoiceChangerTiming(int Piece = 25, int Crossfade = 15, int History = 400, int Allowance = 10)
{
    /// <summary>Gets how long after it was recorded a block is played.</summary>
    internal TimeSpan Delay => TimeSpan.FromMilliseconds((Piece + Allowance) * 10);
}
