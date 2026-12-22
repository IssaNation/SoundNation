namespace SoundNation.Audio.Mixing;

/// <summary>
/// The sounds playing on one output: a fixed set of <see cref="Voice"/> slots, mixed together. The
/// control side decides which slot a sound gets (<see cref="VoiceRegistry"/>), so the audio thread never
/// has to refuse one.
/// </summary>
internal sealed class VoicePool
{
    /// <summary>The most sounds that play at once; one more fades out the oldest.</summary>
    public const int MaxPlaying = 32;

    /// <summary>All slots: those for playing sounds plus 16 for sounds still fading out.</summary>
    public const int Capacity = MaxPlaying + 16;

    /// <summary>Fade-in on start and resume, and each half of a restart: 5 ms, short enough to keep the attack, long enough not to click.</summary>
    public const int FadeInFrames = AudioEngineFormat.SampleRate * 5 / 1000;

    /// <summary>Fade-out on stop and pause: 10 ms.</summary>
    public const int FadeOutFrames = AudioEngineFormat.SampleRate * 10 / 1000;

    /// <summary>Fade at the end of a clip that does not loop: 2 ms.</summary>
    public const int TailFadeFrames = AudioEngineFormat.SampleRate * 2 / 1000;

    /// <summary>How long a new gain takes to apply: 10 ms.</summary>
    public const int GainRampFrames = AudioEngineFormat.SampleRate * 10 / 1000;

    private readonly Voice[] _voices = new Voice[Capacity];

    public VoicePool()
    {
        for (var i = 0; i < _voices.Length; i++)
        {
            _voices[i] = new Voice();
        }
    }

    public Voice this[int slot] => _voices[slot];

    /// <summary>Counts the sounds playing, paused or fading out.</summary>
    public int CountActive()
    {
        var count = 0;
        foreach (var voice in _voices)
        {
            if (voice.IsActive)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Adds every active sound to <paramref name="destination"/> (interleaved stereo). Audio thread only.</summary>
    public void MixInto(Span<float> destination)
    {
        foreach (var voice in _voices)
        {
            if (voice.IsActive)
            {
                voice.MixInto(destination);
            }
        }
    }
}
