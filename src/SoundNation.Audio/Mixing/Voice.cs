namespace SoundNation.Audio.Mixing;

/// <summary>
/// One slot for a sound playing on one output: its position, gain and fade. The slots are created up
/// front and reused, so starting a sound never allocates.
/// </summary>
/// <remarks>
/// <para>
/// The control side and the audio thread share a slot without a lock or a queue. The control side owns
/// a slot until <see cref="Begin"/> hands it over; the audio thread then owns it until it publishes that
/// the sound has ended (<see cref="HasEnded"/>). The end is a state and not a message, so it cannot be
/// lost, and the control side does not reuse the slot before it has seen it.
/// </para>
/// <para>
/// While the audio thread owns the slot, the control side only writes what it wants: playing, paused or
/// stopped, a gain, a restart. The audio thread reads that at its next block. A thousand changes
/// between two blocks cost no more than the last one, so no request can be crowded out by others.
/// </para>
/// </remarks>
internal sealed class Voice
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    private const int PhaseFree = 0;
    private const int PhaseLive = 1;
    private const int PhaseEnded = 2;

    private const int RequestPlay = 0;
    private const int RequestPause = 1;
    private const int RequestStop = 2;

    // Written by the control side, read by the audio thread.
    private int _request;
    private int _stopFadeFrames;
    private float _targetGain;
    private int _restarts;

    // Handed back and forth.
    private int _phase;

    // Owned by the audio thread while the phase is live, by the control side otherwise.
    private SoundClip? _clip;
    private int _start;
    private int _frameCount;
    private int _fadeInFrames;
    private float _fadeInStep;
    private int _fadeOutFrames;
    private float _fadeOutStep;
    private bool _loop;
    private int _position;
    private float _envelope;
    private int _restartsDone;
    private bool _rewinding;
    private float _gain;
    private float _gainGoal;
    private float _gainStep;
    private int _gainRampRemaining;
    private bool _endedByItself;

    // Written by the audio thread, read by anyone.
    private int _publishedPosition;

    /// <summary>Gets a value indicating whether the audio thread is playing, fading or holding this sound.</summary>
    public bool IsActive => Volatile.Read(ref _phase) == PhaseLive;

    /// <summary>Gets a value indicating whether the audio thread is done with this sound.</summary>
    public bool HasEnded => Volatile.Read(ref _phase) == PhaseEnded;

    /// <summary>Gets a value indicating whether the sound reached its end, rather than being stopped. Valid once it has ended.</summary>
    public bool EndedByItself => _endedByItself;

    /// <summary>Gets a value indicating whether the sound ended before it saw the latest restart. Valid once it has ended.</summary>
    public bool MissedRestart => _restarts != _restartsDone;

    /// <summary>Gets the position in the part of the clip that plays, in frames.</summary>
    public int Position => Volatile.Read(ref _publishedPosition);

    /// <summary>Hands the slot to the audio thread with a sound to play. Control side only, and not while it is active.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="gain">The gain.</param>
    /// <param name="loop">Whether it repeats.</param>
    /// <param name="part">The part of the clip that plays; all of it if not given.</param>
    public void Begin(SoundClip clip, float gain, bool loop, ClipPart? part = null)
    {
        var (start, length, fadeIn, fadeOut) = part ?? ClipPart.Of(clip, trim: null);

        // A clip cut off in the middle of a wave would click at its end. One that repeats goes on without a gap.
        fadeOut = loop ? fadeOut : Math.Max(fadeOut, VoicePool.TailFadeFrames);
        _clip = clip;
        _start = start;
        _frameCount = length;
        _fadeInFrames = fadeIn;
        _fadeInStep = fadeIn > 0 ? 1f / fadeIn : 0f;
        _fadeOutFrames = fadeOut;
        _fadeOutStep = fadeOut > 0 ? 1f / fadeOut : 0f;
        _loop = loop;
        _position = 0;
        _envelope = 0f;
        _rewinding = false;
        _gain = gain;
        _gainGoal = gain;
        _gainRampRemaining = 0;
        _endedByItself = false;
        _request = RequestPlay;
        _targetGain = gain;
        _restarts = 0;
        _restartsDone = 0;
        Volatile.Write(ref _publishedPosition, 0);

        // Published last: the audio thread touches nothing above before it sees this.
        Volatile.Write(ref _phase, PhaseLive);
    }

    /// <summary>Makes an ended slot available again. Control side only.</summary>
    public void Free() => Volatile.Write(ref _phase, PhaseFree);

    /// <summary>Fades the sound out and ends it. Control side only.</summary>
    public void Stop(int fadeFrames)
    {
        _stopFadeFrames = Math.Max(1, fadeFrames);
        Volatile.Write(ref _request, RequestStop);
    }

    /// <summary>Fades out and holds the position. Control side only; not after <see cref="Stop"/>.</summary>
    public void Pause() => Volatile.Write(ref _request, RequestPause);

    /// <summary>Fades in again from the held position. Control side only; not after <see cref="Stop"/>.</summary>
    public void Resume() => Volatile.Write(ref _request, RequestPlay);

    /// <summary>Fades out briefly and plays from the start. Control side only; not after <see cref="Stop"/>.</summary>
    public void Restart()
    {
        Volatile.Write(ref _restarts, _restarts + 1);
        Volatile.Write(ref _request, RequestPlay);
    }

    /// <summary>Moves to a new gain over 10 ms. Control side only.</summary>
    public void SetGain(float gain) => Volatile.Write(ref _targetGain, gain);

    /// <summary>
    /// Adds the sound's next frames to <paramref name="destination"/> (interleaved stereo). Audio thread
    /// only, and only while the slot is active.
    /// </summary>
    public void MixInto(Span<float> destination)
    {
        // The request before the restarts: a restart also asks to play, and must not be missed when it
        // follows a pause.
        var request = Volatile.Read(ref _request);
        var restarts = Volatile.Read(ref _restarts);
        if (restarts != _restartsDone)
        {
            _restartsDone = restarts;
            _rewinding = true;
        }

        FollowGain(Volatile.Read(ref _targetGain));
        var fall = 1f / (request == RequestStop ? _stopFadeFrames : _rewinding ? VoicePool.FadeInFrames : VoicePool.FadeOutFrames);
        const float Rise = 1f / VoicePool.FadeInFrames;

        var frames = destination.Length / Channels;
        var clip = _clip!;
        var samples = clip.Samples.Span;
        for (var frame = 0; frame < frames; frame++)
        {
            if (_rewinding && !_loop && _position >= _frameCount)
            {
                // The clip ran out during the fade before a restart. It has faded out by itself, so the
                // restart goes on from silence.
                _envelope = 0f;
            }

            if (request == RequestPlay && !_rewinding)
            {
                _envelope = Math.Min(1f, _envelope + Rise);
            }
            else
            {
                _envelope -= fall;
                if (_envelope <= 0f)
                {
                    _envelope = 0f;
                    if (request == RequestStop)
                    {
                        End(byItself: false);
                        return;
                    }

                    if (_rewinding)
                    {
                        _rewinding = false;
                        _position = 0;
                    }

                    if (request == RequestPause)
                    {
                        break;
                    }

                    _envelope = Rise;
                }
            }

            if (_position >= _frameCount)
            {
                if (!_loop)
                {
                    End(byItself: true);
                    return;
                }

                _position = 0;
            }

            if (_gainRampRemaining > 0)
            {
                _gain = --_gainRampRemaining == 0 ? _gainGoal : _gain + _gainStep;
            }

            var gain = _gain * _envelope;
            var left = _frameCount - _position;
            if (left < _fadeOutFrames)
            {
                gain *= left * _fadeOutStep;
            }

            if (_position < _fadeInFrames)
            {
                gain *= _position * _fadeInStep;
            }

            var at = (_start + _position) * Channels;
            destination[frame * Channels] += samples[at] * gain;
            destination[(frame * Channels) + 1] += samples[at + 1] * gain;
            _position++;
        }

        GC.KeepAlive(clip);

        if (!_loop && !_rewinding && _position >= _frameCount)
        {
            // It has played to its end, even if a stop comes before the next block.
            End(byItself: true);
            return;
        }

        Volatile.Write(ref _publishedPosition, _position);
    }

    private void FollowGain(float target)
    {
        if (target != _gainGoal)
        {
            _gainGoal = target;
            _gainRampRemaining = VoicePool.GainRampFrames;
            _gainStep = (target - _gain) / VoicePool.GainRampFrames;
        }
    }

    private void End(bool byItself)
    {
        // Let a clip that is no longer playing be collected.
        _clip = null;
        _endedByItself = byItself;
        Volatile.Write(ref _publishedPosition, _position);
        Volatile.Write(ref _phase, PhaseEnded);
    }
}
