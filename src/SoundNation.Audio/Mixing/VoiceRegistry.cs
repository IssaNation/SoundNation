namespace SoundNation.Audio.Mixing;

/// <summary>
/// The control side of the playing sounds. It gives every sound one slot number, used on each output it
/// plays on, decides what happens at the limit, and notices when a sound has ended everywhere.
/// </summary>
/// <remarks>
/// <para>Callers serialize; the audio threads never touch it.</para>
/// <para>
/// A slot is taken on both outputs at once, and is free again only when the sound has ended on both.
/// Finding a free slot is therefore all that admission takes: from then on no output can refuse the sound.
/// </para>
/// </remarks>
internal sealed class VoiceRegistry
{
    private readonly Entry[] _entries = new Entry[VoicePool.Capacity];
    private long _lastVoiceId;

    public VoiceRegistry()
    {
        for (var i = 0; i < _entries.Length; i++)
        {
            _entries[i] = new Entry(i);
        }
    }

    /// <summary>Gets the number of sounds playing, paused or fading out.</summary>
    public int Count
    {
        get
        {
            var count = 0;
            foreach (var entry in _entries)
            {
                count += entry.IsFree ? 0 : 1;
            }

            return count;
        }
    }

    /// <summary>Starts a sound on the given outputs; <see langword="null"/> is an output that is not running.</summary>
    public PlayResult Play(SoundClip clip, PlayOptions options, OutputMixer? me, OutputMixer? others)
    {
        me = options.MeSend > 0f ? me : null;
        others = options.OthersSend > 0f ? others : null;
        if (me is null && others is null)
        {
            return new PlayResult(VoiceId.None, AudioOutputs.None, PlayRefusal.NoOutput);
        }

        Entry? free = null;
        Entry? oldest = null;
        var playing = 0;
        foreach (var entry in _entries)
        {
            if (entry.IsFree)
            {
                free ??= entry;
            }
            else if (entry.StopReason is null)
            {
                playing++;
                if (oldest is null || entry.Id.Value < oldest.Id.Value)
                {
                    oldest = entry;
                }
            }
        }

        if (free is null)
        {
            // Every spare slot holds a sound that is still fading out. Nothing has been changed yet.
            return new PlayResult(VoiceId.None, AudioOutputs.None, PlayRefusal.VoiceLimit);
        }

        if (playing >= VoicePool.MaxPlaying)
        {
            oldest!.Stop(VoicePool.FadeOutFrames, VoiceEndReason.Replaced);
        }

        free.Begin(new VoiceId(++_lastVoiceId), clip, options, me, others);
        return new PlayResult(free.Id, free.Outputs, PlayRefusal.None);
    }

    public void Stop(VoiceId voice, int fadeFrames) => Find(voice)?.Stop(fadeFrames, VoiceEndReason.Stopped);

    public void StopAll(int fadeFrames)
    {
        foreach (var entry in _entries)
        {
            if (!entry.IsFree)
            {
                entry.Stop(fadeFrames, VoiceEndReason.Stopped);
            }
        }
    }

    public void Pause(VoiceId voice) => Find(voice)?.Pause();

    public void Resume(VoiceId voice) => Find(voice)?.Resume();

    public void Restart(VoiceId voice) => Find(voice)?.Restart();

    public void SetGain(VoiceId voice, float gain) => Find(voice)?.SetGain(gain);

    /// <summary>Ends every sound on an output that closes. A sound that also plays on the other output goes on there.</summary>
    public void Detach(OutputMixer mixer)
    {
        foreach (var entry in _entries)
        {
            entry.Detach(mixer);
        }
    }

    /// <summary>Marks every sound as ending because the engine stops, for the outputs' <see cref="Detach"/> that follows.</summary>
    public void StopForEngine()
    {
        foreach (var entry in _entries)
        {
            if (!entry.IsFree)
            {
                entry.Stop(VoicePool.FadeOutFrames, VoiceEndReason.EngineStopped);
            }
        }
    }

    /// <summary>Frees the slots of the sounds that have ended everywhere, and reports each one once.</summary>
    public void Collect(Action<VoiceId, long, VoiceEndReason> onEnded)
    {
        foreach (var entry in _entries)
        {
            if (!entry.IsFree && entry.HasEnded())
            {
                var (id, tag, reason) = (entry.Id, entry.Tag, entry.EndReason);
                entry.Free();
                onEnded(id, tag, reason);
            }
        }
    }

    /// <summary>Lists the sounds, oldest slot first. Allocates nothing.</summary>
    /// <returns>The number written to <paramref name="destination"/>.</returns>
    public int GetVoices(Span<VoiceInfo> destination)
    {
        var count = 0;
        foreach (var entry in _entries)
        {
            if (count == destination.Length)
            {
                break;
            }

            if (!entry.IsFree)
            {
                destination[count++] = entry.Describe();
            }
        }

        return count;
    }

    private Entry? Find(VoiceId voice)
    {
        if (voice.IsNone)
        {
            return null;
        }

        foreach (var entry in _entries)
        {
            if (entry.Id == voice)
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>One sound: what it was started with, and the outputs it is still on.</summary>
    private sealed class Entry(int slot)
    {
        private SoundClip? _clip;
        private ClipPart _part;
        private PlayOptions _options = PlayOptions.Default;
        private float _gain;
        private bool _paused;
        private bool _finished;
        private int _stopFade;
        private int _lastPosition;

        // Null once the sound is no longer on that output.
        private OutputMixer? _me;
        private OutputMixer? _others;

        public VoiceId Id { get; private set; }

        public long Tag => _options.Tag;

        public bool IsFree => Id.IsNone;

        /// <summary>Gets why the sound was told to stop, or <see langword="null"/> while it plays.</summary>
        public VoiceEndReason? StopReason { get; private set; }

        public VoiceEndReason EndReason => StopReason ?? (_finished ? VoiceEndReason.Finished : VoiceEndReason.OutputLost);

        public AudioOutputs Outputs =>
            (_me is null ? AudioOutputs.None : AudioOutputs.Me) | (_others is null ? AudioOutputs.None : AudioOutputs.Others);

        public void Begin(VoiceId id, SoundClip clip, PlayOptions options, OutputMixer? me, OutputMixer? others)
        {
            Id = id;
            _clip = clip;
            _part = ClipPart.Of(clip, options.Trim);
            _options = options;
            _gain = options.Gain;
            _paused = false;
            _finished = false;
            _lastPosition = 0;
            StopReason = null;
            _me = me;
            _others = others;
            Begin(me, options.MeSend);
            Begin(others, options.OthersSend);
        }

        public void Stop(int fadeFrames, VoiceEndReason reason)
        {
            if (HasEnded())
            {
                // It was over before this, and only waits to be collected.
                return;
            }

            // A second stop counts only if it is quicker, as when "stop all" follows a long fade.
            if (StopReason is null || fadeFrames < _stopFade)
            {
                StopReason ??= reason;
                _stopFade = fadeFrames;
                _me?.Voices[slot].Stop(fadeFrames);
                _others?.Voices[slot].Stop(fadeFrames);
            }
        }

        public void Pause()
        {
            if (StopReason is null)
            {
                _paused = true;
                _me?.Voices[slot].Pause();
                _others?.Voices[slot].Pause();
            }
        }

        public void Resume()
        {
            if (StopReason is null)
            {
                _paused = false;
                _me?.Voices[slot].Resume();
                _others?.Voices[slot].Resume();
            }
        }

        public void Restart()
        {
            if (StopReason is null)
            {
                _paused = false;
                _finished = false;
                Restart(_me, _options.MeSend);
                Restart(_others, _options.OthersSend);
            }
        }

        public void SetGain(float gain)
        {
            _gain = gain;
            _me?.Voices[slot].SetGain(gain * _options.MeSend);
            _others?.Voices[slot].SetGain(gain * _options.OthersSend);
        }

        public void Detach(OutputMixer mixer)
        {
            if (_me == mixer)
            {
                NoteEnd(mixer);
                _me = null;
            }

            if (_others == mixer)
            {
                NoteEnd(mixer);
                _others = null;
            }
        }

        /// <summary>Checks whether the sound has ended on every output it is on. The slots stay taken until then.</summary>
        public bool HasEnded()
        {
            // Both are looked at: one that missed a restart has to begin again.
            var me = HasEnded(_me, _options.MeSend);
            var others = HasEnded(_others, _options.OthersSend);
            return me && others;
        }

        public void Free()
        {
            _me?.Voices[slot].Free();
            _others?.Voices[slot].Free();
            _me = null;
            _others = null;
            _clip = null;
            Id = VoiceId.None;
        }

        public VoiceInfo Describe()
        {
            var state = StopReason is not null ? VoicePlayState.Ending : _paused ? VoicePlayState.Paused : VoicePlayState.Playing;
            var position = (_me ?? _others)?.Voices[slot].Position ?? _lastPosition;
            return new VoiceInfo(Id, Tag, state, Outputs, AudioEngineFormat.ToDuration(position), AudioEngineFormat.ToDuration(_part.Length));
        }

        private void Begin(OutputMixer? mixer, float send)
        {
            mixer?.Voices[slot].Begin(_clip!, _gain * send, _options.Loop, _part);
            if (_paused)
            {
                mixer?.Voices[slot].Pause();
            }
        }

        private void Restart(OutputMixer? mixer, float send)
        {
            if (mixer is null)
            {
                return;
            }

            // The outputs run on their own clocks, so one can reach the end a moment before the other.
            if (mixer.Voices[slot].HasEnded)
            {
                Begin(mixer, send);
            }
            else
            {
                mixer.Voices[slot].Restart();
            }
        }

        private bool HasEnded(OutputMixer? mixer, float send)
        {
            if (mixer is null)
            {
                return true;
            }

            var voice = mixer.Voices[slot];
            if (!voice.HasEnded)
            {
                return false;
            }

            if (voice.MissedRestart && StopReason is null)
            {
                Begin(mixer, send);
                return false;
            }

            NoteEnd(mixer);
            return true;
        }

        private void NoteEnd(OutputMixer mixer)
        {
            var voice = mixer.Voices[slot];
            _finished |= voice.HasEnded && voice.EndedByItself;
            _lastPosition = voice.Position;
        }
    }
}
