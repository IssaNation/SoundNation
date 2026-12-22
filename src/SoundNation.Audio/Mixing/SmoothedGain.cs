namespace SoundNation.Audio.Mixing;

/// <summary>
/// A gain that moves to a new value in a straight line across one block instead of jumping, so a
/// fader or mute change never clicks.
/// </summary>
internal sealed class SmoothedGain
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    public SmoothedGain(float initial = 0f)
    {
        Current = initial;
    }

    /// <summary>Gets the gain reached at the end of the last block.</summary>
    public float Current { get; private set; }

    /// <summary>Jumps to a gain. Only for when nothing is playing, so that the jump cannot be heard.</summary>
    public void Reset(float gain) => Current = gain;

    /// <summary>
    /// Adds <paramref name="source"/> times the gain to <paramref name="destination"/>, ramping from
    /// the current gain to <paramref name="target"/> over the block.
    /// </summary>
    public void MixInto(ReadOnlySpan<float> source, Span<float> destination, float target)
    {
        var frames = source.Length / Channels;
        var start = Current;
        Current = target;
        if (frames == 0)
        {
            return;
        }

        if (start == target)
        {
            if (target == 0f)
            {
                return;
            }

            for (var i = 0; i < frames * Channels; i++)
            {
                destination[i] += source[i] * target;
            }

            return;
        }

        var step = (target - start) / frames;
        for (var frame = 0; frame < frames; frame++)
        {
            var gain = start + (step * (frame + 1));
            destination[frame * Channels] += source[frame * Channels] * gain;
            destination[(frame * Channels) + 1] += source[(frame * Channels) + 1] * gain;
        }
    }
}
