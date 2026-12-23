namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// Takes noise out of a voice, one frame of 10 ms after the other.
/// </summary>
/// <remarks>
/// The control side makes one for each opened microphone. After that only the capture thread uses it, so the real-time rules apply to
/// <see cref="Process"/> and <see cref="Reset"/>.
/// </remarks>
internal interface INoiseSuppressor
{
    /// <summary>The length of a frame: 10 ms at 48 kHz.</summary>
    const int FrameLength = 480;

    /// <summary>How many frames later a frame comes out: what goes in with one call comes out with the second call after it.</summary>
    const int DelayFrames = 2;

    /// <summary>
    /// Forgets everything it has heard, as if it were new: no sample that comes out afterwards depends on one that went in before.
    /// </summary>
    void Reset();

    /// <summary>
    /// Takes one frame, and gives back the one from <see cref="DelayFrames"/> calls before without its noise. After a reset the
    /// first frame is silent, and the second holds at most a faint trace of the beginning that comes with the third.
    /// </summary>
    /// <param name="input">Mono samples; 1 is full scale. Every one is a finite number.</param>
    /// <param name="output">Receives as many samples. It does not overlap the input.</param>
    /// <param name="strength">The part of the noise to take away, from 0 (nothing) to 1 (as much as possible).</param>
    void Process(ReadOnlySpan<float> input, Span<float> output, float strength);
}
