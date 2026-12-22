using SoundNation.Core.Library;

namespace SoundNation.Audio.Mixing;

/// <summary>
/// The part of a clip that a voice plays, in whole frames inside the clip. Worked out on the control side, so that
/// the audio thread has nothing to check.
/// </summary>
/// <param name="Start">The first frame.</param>
/// <param name="Length">The number of frames.</param>
/// <param name="FadeIn">How many frames it fades in for, from its start.</param>
/// <param name="FadeOut">How many frames it fades out for, up to its end. With the fade in no more than the length.</param>
internal readonly record struct ClipPart(int Start, int Length, int FadeIn, int FadeOut)
{
    /// <summary>
    /// Works out the part of a clip that a trim leaves.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="trim">The trim, with any values, or <see langword="null"/> for the whole clip.</param>
    public static ClipPart Of(SoundClip clip, SoundTrim? trim)
    {
        var frames = clip.FrameCount;
        if (trim is null)
        {
            return new(0, frames, 0, 0);
        }

        var part = trim.FitTo((double)frames / AudioEngineFormat.SampleRate);
        var (start, end) = (ToFrames(part.Start, frames), ToFrames(part.End!.Value, frames));
        if (start >= end)
        {
            // Less than a frame is left of it.
            (start, end) = (0, frames);
        }

        var fadeIn = ToFrames(part.FadeIn, end - start);
        return new(start, end - start, fadeIn, ToFrames(part.FadeOut, end - start - fadeIn));
    }

    private static int ToFrames(double seconds, int max) => (int)Math.Clamp(Math.Round(seconds * AudioEngineFormat.SampleRate), 0, max);
}
