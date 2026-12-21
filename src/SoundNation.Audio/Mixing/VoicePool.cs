namespace SoundNation.Audio.Mixing;

/// <summary>
/// The sounds playing on one output: a fixed set of voices, mixed together. Audio thread only.
/// </summary>
internal sealed class VoicePool
{
    /// <summary>The default number of sounds that can play at once on one output.</summary>
    public const int DefaultCapacity = 64;

    /// <summary>Fade-in on start: 5 ms, short enough to keep the attack, long enough not to click.</summary>
    public static readonly int FadeInFrames = AudioEngineFormat.SampleRate * 5 / 1000;

    /// <summary>Fade-out on stop: 10 ms.</summary>
    public static readonly int FadeOutFrames = AudioEngineFormat.SampleRate * 10 / 1000;

    private readonly Voice[] _voices;

    public VoicePool(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _voices = new Voice[capacity];
        for (var i = 0; i < capacity; i++)
        {
            _voices[i] = new Voice();
        }
    }

    public int Capacity => _voices.Length;

    /// <summary>Gets the number of voices playing or fading out.</summary>
    public int ActiveCount
    {
        get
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
    }

    /// <summary>Gets the number of sounds not started because every voice was busy.</summary>
    public long Rejected { get; private set; }

    /// <summary>Starts a clip. Returns <see langword="false"/> and counts it when every voice is busy.</summary>
    public bool Start(VoiceId id, SoundClip clip, float gain, bool loop)
    {
        foreach (var voice in _voices)
        {
            if (!voice.IsActive)
            {
                voice.Start(id, clip, gain, loop, FadeInFrames);
                return true;
            }
        }

        Rejected++;
        return false;
    }

    /// <summary>Fades out one voice. Unknown or finished voices are ignored.</summary>
    public void Stop(VoiceId id)
    {
        foreach (var voice in _voices)
        {
            if (voice.IsActive && voice.Id == id)
            {
                voice.Stop(FadeOutFrames);
                return;
            }
        }
    }

    /// <summary>Fades out every voice.</summary>
    public void StopAll()
    {
        foreach (var voice in _voices)
        {
            voice.Stop(FadeOutFrames);
        }
    }

    /// <summary>Adds every active voice to <paramref name="destination"/> (interleaved stereo).</summary>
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
