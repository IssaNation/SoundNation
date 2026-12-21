namespace SoundNation.Audio.Mixing;

/// <summary>
/// One playing instance of a clip on one output: its position, gain and fade. The pool creates
/// all voices up front and reuses them, so starting a sound never allocates.
/// </summary>
internal sealed class Voice
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    private float[] _samples = [];
    private int _frameCount;
    private int _position;
    private float _gain;
    private bool _loop;
    private float _envelope;
    private float _envelopeStep;
    private bool _stopping;

    public bool IsActive { get; private set; }

    public VoiceId Id { get; private set; }

    public void Start(VoiceId id, SoundClip clip, float gain, bool loop, int fadeInFrames)
    {
        Id = id;
        _samples = clip.Samples;
        _frameCount = clip.FrameCount;
        _position = 0;
        _gain = gain;
        _loop = loop;
        _envelope = 0f;
        _envelopeStep = 1f / Math.Max(1, fadeInFrames);
        _stopping = false;
        IsActive = _frameCount > 0;
    }

    /// <summary>Starts a fade to silence from wherever the envelope is; the voice ends when it reaches zero.</summary>
    public void Stop(int fadeOutFrames)
    {
        if (!IsActive || _stopping)
        {
            return;
        }

        _stopping = true;
        _envelopeStep = _envelope / Math.Max(1, fadeOutFrames);
        if (_envelope <= 0f)
        {
            Release();
        }
    }

    /// <summary>Adds this voice's next frames to <paramref name="destination"/> (interleaved stereo).</summary>
    public void MixInto(Span<float> destination)
    {
        var frames = destination.Length / Channels;
        var samples = _samples;
        for (var frame = 0; frame < frames; frame++)
        {
            if (_position >= _frameCount)
            {
                if (!_loop)
                {
                    Release();
                    return;
                }

                _position = 0;
            }

            if (_stopping)
            {
                _envelope -= _envelopeStep;
                if (_envelope <= 0f)
                {
                    Release();
                    return;
                }
            }
            else if (_envelope < 1f)
            {
                _envelope = Math.Min(1f, _envelope + _envelopeStep);
            }

            var gain = _gain * _envelope;
            var at = _position * Channels;
            destination[frame * Channels] += samples[at] * gain;
            destination[(frame * Channels) + 1] += samples[at + 1] * gain;
            _position++;
        }
    }

    private void Release()
    {
        IsActive = false;
        Id = VoiceId.None;

        // Let a clip that is no longer playing be collected.
        _samples = [];
        _frameCount = 0;
    }
}
