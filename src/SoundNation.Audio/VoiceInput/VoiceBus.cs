using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput.Effects;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// Turns microphone packets into the voice others hear and writes it into one queue per output: either the
/// microphone, or what an <see cref="IExternalVoiceTransport"/> makes of it, both with the user's effects.
/// </summary>
/// <remarks>
/// <para>
/// It runs on the capture thread, so the microphone is its clock; it belongs to one opened microphone and
/// is not reused. Real-time rules apply to everything but the constructor and <see cref="SetTarget"/>.
/// </para>
/// <para>
/// External audio is played one 10 ms block for every 10 ms of microphone time. Voice changers deliver in
/// batches, so playing starts two blocks after the first batch of a session arrives; the blocks of each
/// batch then last until just after the next one is due. Which block belongs to which 10 ms is fixed from
/// there on: a block that misses its time is dropped, not played late. A source that was stuck, and
/// answers with audio older than its declared latency allows, gets a new session to begin again with.
/// </para>
/// <para>
/// Everything written to an output carries the time the microphone recorded it, and the output decides by
/// that time whether it may still be heard (<see cref="DriftCorrector"/>). When Windows does not vouch for
/// the time, the bus assumes the oldest it can be.
/// </para>
/// <para>
/// The effects (<see cref="VoiceChain"/>) come after what is too old was dropped. They begin anew with every session, and after every
/// gap in the times, so nothing from before either comes out of them later. An external source gets the voice cleaned, and what it
/// gives back is shaped; the silence that the bus makes itself is not.
/// </para>
/// </remarks>
internal sealed class VoiceBus
{
    /// <summary>The spare blocks kept between a batch's arrival and its playing.</summary>
    public const int MarginBlocks = 2;

    /// <summary>The blocks beyond a full batch and the margin that may pile up before the excess is dropped.</summary>
    public const int ResyncSlackBlocks = 4;

    /// <summary>The missed blocks in a row that make a stall: 100 ms.</summary>
    public const int StallBlocks = 10;

    private const int BlockFrames = VoiceBlockFormat.FrameCount;
    private const int Channels = AudioEngineFormat.ChannelCount;
    private const int BlocksPerSecond = VoiceBlockFormat.SampleRate / BlockFrames;
    private const int DecayFrames = VoiceBlockFormat.SampleRate * 5 / 1000;
    private const int JoinFrames = VoiceBlockFormat.SampleRate * 2 / 1000;

    // A block may be this much older than the transport's latency when a session starts to play, and this
    // much older when it is played: it has waited for the margin by then, and capture times jitter.
    private const int StartSlackBlocks = ResyncSlackBlocks;
    private const int PlaySlackBlocks = MarginBlocks + (2 * ResyncSlackBlocks);

    // How far a packet's capture time may lie from now and still be believed. A packet at the limit still has
    // 100 ms to spare before the outputs find it too old: a driver whose clock is off by more is not believed,
    // rather than never heard.
    private const long MaxPacketAge = DriftCorrector.AgeAllowance - (AudioClock.TicksPerSecond / 10);
    private const long MaxPacketLead = AudioClock.TicksPerSecond / 20;

    // Without times, how far the packets may fall behind before this thread counts as having been held up. It
    // is more than ordinary jitter, and still leaves the packets new enough to be heard.
    private const long MaxUntimedLag = AudioClock.TicksPerSecond * 12 / 100;

    // Without times, how fast a delay is forgotten, as a part of the time that is received: a packet that
    // was lost must not make all the later ones look old for good.
    private const int UntimedCatchUp = 10;

    // How long packets without a time may simply follow on from the last one that had one. After that the
    // microphone's clock may have run too far away from this PC's.
    private const long MaxUntimedRun = AudioClock.TicksPerSecond;

    // How far apart the times of two packets, or blocks, that follow each other may be. More is a gap: audio was lost, or the PC slept.
    private const long MaxJitter = AudioClock.TicksPerSecond / 50;

    private readonly VoiceRouting _routing;
    private readonly MixerParameters _parameters;
    private readonly PeakMeter _meter;
    private readonly TimeProvider _time;
    private readonly int _epoch;
    private readonly long _undeliveredFrames;
    private readonly long _captureDelay;
    private readonly AudioRingBuffer?[] _targets = new AudioRingBuffer?[2];
    private readonly VoiceChain _effects;
    private readonly WindowedRange _effectsTime = new();

    private readonly float[] _input = new float[BlockFrames];
    private readonly float[] _output = new float[BlockFrames];
    private readonly float[] _stereo = new float[BlockFrames * Channels];
    private readonly float[] _cleaned = new float[VoiceChain.BlockFrames * Channels];
    private int _inputFill;
    private long _inputTime;

    // Up to when the microphone's audio has been received, on the clock of its packets.
    private long _receivedUntil = long.MaxValue;

    // The same for the last packet whose time Windows vouched for.
    private long _timedUntil = long.MaxValue;

    // When what is in _output was recorded.
    private long _outputTime;

    // The voice session.
    private int _session;
    private bool _discarding;
    private long _discardUntimed;

    // The external source within the session.
    private ExternalVoiceLink? _link;
    private long _inputSequence;
    private bool _sessionStartSent;
    private bool _inputGap;
    private bool _anchored;
    private int _marginRemaining;
    private long _nextSequence;
    private long _lastPlayed;
    private int _missedInARow;
    private float _lastSample;

    // Up to when the source's audio has been shaped, on the clock of its blocks.
    private long _shapedUntil;

    // How long the source has owed an answer. Sessions that began because it had none do not set it back.
    private int _blocksWaited;
    private bool _keepWaiting;

    // Survives sessions: the source has stalled or not answered, and has not recovered since.
    private bool _outage;
    private bool _notRespondingRaised;

    private long _blocksSubmitted;
    private long _inputBlocksDropped;
    private long _blocksPlayed;
    private long _lateBlocks;
    private long _staleBlocks;
    private long _missingBlocks;
    private long _gaps;
    private long _stalls;
    private long _resyncs;
    private double _latencyMilliseconds = double.NaN;

    /// <param name="routing">What feeds the bus.</param>
    /// <param name="parameters">The mutes.</param>
    /// <param name="meter">The voice's meter.</param>
    /// <param name="time">The clock.</param>
    /// <param name="epoch">Which links this microphone may use: see <see cref="ExternalVoiceLink.Epoch"/>.</param>
    /// <param name="buffer">The device buffer: the most audio that can wait there for this thread.</param>
    /// <param name="captureDelay">The most audio that can be on its way through the driver before it gets there.</param>
    /// <param name="effects">The effects, for this bus alone.</param>
    public VoiceBus(
        VoiceRouting routing,
        MixerParameters parameters,
        PeakMeter meter,
        TimeProvider time,
        int epoch,
        TimeSpan buffer,
        TimeSpan captureDelay,
        VoiceChain? effects = null)
    {
        _routing = routing;
        _parameters = parameters;
        _meter = meter;
        _time = time;
        _epoch = epoch;
        _undeliveredFrames = AudioEngineFormat.ToFrames(buffer + captureDelay);
        _captureDelay = captureDelay.Ticks;
        _effects = effects ?? new VoiceChain(new RnNoise(), new PeakMeter());
        StartSession();
    }

    /// <summary>Gets what happened to the external source, for the control side to pass on.</summary>
    public SpscQueue<EngineEventKind> Events { get; } = new(64);

    /// <summary>Gets the longest that a packet took with effects on, or NaN before one did. Any thread.</summary>
    public double MaxEffectsMilliseconds => _effectsTime.Max;

    /// <summary>Sets the queue that carries the voice to one output, or <see langword="null"/> for none. Control side.</summary>
    /// <param name="output">0 for me, 1 for others.</param>
    /// <param name="ring">The queue. This bus becomes its only writer.</param>
    public void SetTarget(int output, AudioRingBuffer? ring) => Volatile.Write(ref _targets[output], ring);

    /// <summary>Starts <see cref="MaxEffectsMilliseconds"/> anew. Any thread.</summary>
    public void ResetWindows() => _effectsTime.RequestReset();

    /// <summary>
    /// Takes one microphone packet.
    /// </summary>
    /// <param name="packet">Interleaved stereo samples.</param>
    /// <param name="captureTime">When its first sample was recorded, on the <see cref="AudioClock"/>.</param>
    /// <param name="captureTimeValid">Whether Windows vouches for that time.</param>
    /// <returns>The frames that did not fit into an output's queue, added up over the outputs.</returns>
    public int Process(ReadOnlySpan<float> packet, long captureTime, bool captureTimeValid)
    {
        // The session before the source: see VoiceSession.
        var session = _routing.Session.Id;
        if (session != _session)
        {
            _session = session;
            StartDiscarding();
            StartSession();
        }

        var now = AudioClock.Now(_time);
        var timed = captureTimeValid && now - captureTime is >= -MaxPacketLead and <= MaxPacketAge;
        if (!timed && FollowsTimedPacket(now))
        {
            // It was recorded right after the packet before it. If any were lost in between it is newer than
            // that, which is the harmless way to be wrong.
            captureTime = _receivedUntil;
            timed = true;
        }
        else if (!timed)
        {
            captureTime = GuessCaptureTime(now, packet.Length / Channels);
            _timedUntil = long.MaxValue;
        }
        else
        {
            _timedUntil = captureTime + AudioClock.FromFrames(packet.Length / Channels);
        }

        // A guess that goes back is no gap: it corrects itself, and taking audio for older than it is does no harm.
        var apart = captureTime - _receivedUntil;
        if (_effects.Way != VoiceWay.Untouched && (apart > MaxJitter || (timed && apart < -MaxJitter)))
        {
            _effects.Reset();
            _inputFill = 0;
        }

        _receivedUntil = captureTime + AudioClock.FromFrames(packet.Length / Channels);

        if (_discarding || timed)
        {
            packet = DropOlderThanSession(packet, ref captureTime, timed);
        }

        if (packet.IsEmpty)
        {
            return 0;
        }

        var source = _routing.Source;
        if (_effects.Way != VoiceWay.Untouched && source != VoiceSource.None)
        {
            var started = _time.GetTimestamp();
            var dropped = ProcessWithEffects(packet, captureTime, source);
            _effectsTime.Add(_time.GetElapsedTime(started).TotalMilliseconds);
            return dropped;
        }

        return source switch
        {
            VoiceSource.Microphone => Write(packet, captureTime),
            VoiceSource.External => ProcessExternal(packet, captureTime),
            _ => 0,
        };
    }

    /// <summary>Reads the counters and the external source's state. Any thread; allocates nothing.</summary>
    public VoiceBusStatistics GetStatistics() => new()
    {
        State = Volatile.Read(ref _outage) ? VoiceBusState.ExternalStalled
            : Volatile.Read(ref _anchored) ? VoiceBusState.ExternalRunning
            : VoiceBusState.ExternalStarting,
        BlocksSubmitted = Volatile.Read(ref _blocksSubmitted),
        InputBlocksDropped = Volatile.Read(ref _inputBlocksDropped),
        BlocksPlayed = Volatile.Read(ref _blocksPlayed),
        LateBlocks = Volatile.Read(ref _lateBlocks),
        StaleBlocks = Volatile.Read(ref _staleBlocks),
        MissingBlocks = Volatile.Read(ref _missingBlocks),
        Gaps = Volatile.Read(ref _gaps),
        Stalls = Volatile.Read(ref _stalls),
        Resyncs = Volatile.Read(ref _resyncs),
        LatencyMilliseconds = Volatile.Read(ref _latencyMilliseconds),
    };

    private static void ToStereo(ReadOnlySpan<float> mono, Span<float> stereo)
    {
        for (var i = 0; i < mono.Length; i++)
        {
            stereo[i * Channels] = mono[i];
            stereo[(i * Channels) + 1] = mono[i];
        }
    }

    private static void Count(ref long counter) => Volatile.Write(ref counter, counter + 1);

    private void StartSession()
    {
        _inputFill = 0;
        _inputSequence = 0;
        _sessionStartSent = false;
        _inputGap = false;
        _blocksWaited = _keepWaiting ? _blocksWaited : 0;
        _keepWaiting = false;
        Volatile.Write(ref _anchored, false);
        _missedInARow = 0;
        _lastSample = 0f;
        _shapedUntil = long.MaxValue;
        _effects.Begin(_routing.Effects);
    }

    private void StartDiscarding()
    {
        _discarding = true;
        _discardUntimed = _undeliveredFrames;
    }

    // Whether a packet without a usable time can take it from the ones before it.
    private bool FollowsTimedPacket(long now) =>
        _timedUntil != long.MaxValue
        && _receivedUntil - _timedUntil < MaxUntimedRun
        && now - _receivedUntil is >= -MaxPacketLead and <= MaxPacketAge;

    // Nothing says when the packet was recorded. The slowest driver would have needed its full delay to get it
    // here just now. It also follows on from the packet before it: after this thread was held up, the first
    // packets are the ones that waited in the device buffer, and not from just now. If they have waited too
    // long, everything that can have waited is dropped. Real packets can also have been lost meanwhile, so a
    // small delay is forgotten again.
    private long GuessCaptureTime(long now, int frames)
    {
        var newest = now - AudioClock.FromFrames(frames) - _captureDelay;
        if (_receivedUntil == long.MaxValue)
        {
            return newest;
        }

        if (newest - _receivedUntil > MaxUntimedLag)
        {
            StartDiscarding();
            _inputFill = 0;
            return newest;
        }

        return Math.Min(newest, _receivedUntil + (AudioClock.FromFrames(frames) / UntimedCatchUp));
    }

    // What the microphone recorded before the session began can still be on its way: in the rest of a
    // packet, or in several packets when this thread was held up. The first one that is known to be newer ends
    // the search. But the times of packets jitter and can overlap, so each time is looked at also after that:
    // the effects would remember what is older than the session.
    private ReadOnlySpan<float> DropOlderThanSession(ReadOnlySpan<float> packet, scoped ref long captureTime, bool timed)
    {
        var frames = packet.Length / Channels;
        if (!timed)
        {
            // Nothing says how old it is. But all that was recorded before this thread saw the session had
            // to fit into the driver and the device buffer, so after that much audio the rest is newer.
            // Counting the audio rather than the time holds also when this thread is held up meanwhile.
            _discardUntimed -= frames;
            _discarding = _discardUntimed > 0;
            return [];
        }

        var older = (int)Math.Clamp(AudioClock.ToFrames(_routing.Session.StartedAt - captureTime), 0, frames);
        _discarding &= older == frames;
        captureTime += AudioClock.FromFrames(older);
        return packet[(older * Channels)..];
    }

    private int ProcessWithEffects(ReadOnlySpan<float> packet, long captureTime, VoiceSource source)
    {
        _effects.Use(_routing.Effects);
        var frames = packet.Length / Channels;
        var dropped = 0;

        // When a new session begins meanwhile, the rest is older than it.
        for (var at = 0; at < frames && _routing.Session.Id == _session;)
        {
            at += _effects.Clean(packet, at, captureTime);
            var voice = _effects.Voice;
            if (voice.IsEmpty)
            {
                continue;
            }

            var times = _effects.Times;
            var cleaned = _cleaned.AsSpan(0, voice.Length * Channels);
            if (source == VoiceSource.External)
            {
                ToStereo(voice, cleaned);
                dropped += ProcessExternal(cleaned, times[0]);
            }
            else
            {
                _effects.Shape(voice);
                ToStereo(voice, cleaned);
                dropped += Write(cleaned, times[0], times);
            }
        }

        return dropped;
    }

    // Without times for each frame, the frames follow on from the capture time.
    private int Write(ReadOnlySpan<float> samples, long captureTime, ReadOnlySpan<long> times = default, long latency = 0)
    {
        var frames = samples.Length / Channels;
        var dropped = 0;
        for (var i = 0; i < _targets.Length; i++)
        {
            // The output of a closed queue has stopped (its device went away). Filling the queue
            // would count every packet after that as an overrun, though nobody hears a gap.
            if (Volatile.Read(ref _targets[i]) is not { IsReaderClosed: false } ring)
            {
                continue;
            }

            if (ring.Session != _session)
            {
                ring.MarkSession(_session, latency + _effects.Delay);
            }

            dropped += frames - (times.IsEmpty ? ring.Write(samples, captureTime) : ring.Write(samples, times));
        }

        _meter.Update(PeakMeter.PeakOf(samples), frames);
        return dropped;
    }

    private int ProcessExternal(ReadOnlySpan<float> packet, long captureTime)
    {
        // A link is for one microphone's thread only. One that was given up can wake up at any time, and must
        // not take what was sent through the link made for the next one.
        var link = _routing.Link is { } current && current.Epoch == _epoch ? current : null;
        if (link != _link)
        {
            // A new link comes with a new session, so only what outlives a session is left to clear.
            _link = link;
            Volatile.Write(ref _outage, false);
            _notRespondingRaised = false;
        }

        var muted = _parameters.IsMuted(EngineChannel.Microphone);
        var dropped = 0;
        for (var at = 0; at < packet.Length; at += Channels)
        {
            if (_inputFill == 0)
            {
                _inputTime = captureTime + AudioClock.FromFrames(at / Channels);
            }

            _input[_inputFill++] = (packet[at] + packet[at + 1]) * 0.5f;
            if (_inputFill < BlockFrames)
            {
                continue;
            }

            _inputFill = 0;
            if (link is not null && !muted)
            {
                Submit(link);
            }

            RenderNextBlock(link);
            ToStereo(_output, _stereo);
            dropped += Write(_stereo, _outputTime, latency: link?.MaxLatency.Ticks ?? 0);
            if (_routing.Session.Id != _session)
            {
                // A new session began, here at a stall or on the control side. The rest is older than it.
                break;
            }
        }

        return dropped;
    }

    private void Submit(ExternalVoiceLink link)
    {
        var marks = (_sessionStartSent ? VoiceBlockMarks.None : VoiceBlockMarks.SessionStart)
            | (_inputGap ? VoiceBlockMarks.InputGap : VoiceBlockMarks.None);
        if (link.TrySubmit(new VoiceBlockHeader(VoiceBlockFormat.Version, marks, (uint)_session, _inputSequence, _inputTime), _input))
        {
            _sessionStartSent = true;
            _inputGap = false;
            Count(ref _blocksSubmitted);
        }
        else
        {
            _inputGap = true;
            Count(ref _inputBlocksDropped);
        }

        _inputSequence++;
    }

    // Fills _output with the next 10 ms: a block, or silence.
    private void RenderNextBlock(ExternalVoiceLink? link)
    {
        _outputTime = _inputTime;
        if (link is null || (!_anchored && !TryAnchor(link)))
        {
            Decay();
            return;
        }

        if (_marginRemaining > 0)
        {
            _marginRemaining--;
            Decay();
            return;
        }

        if (!TryPlay(link))
        {
            Decay();
            if (_routing.Session.Id != _session)
            {
                return;
            }

            Count(ref _missingBlocks);
            _nextSequence++;
            if (++_missedInARow == StallBlocks)
            {
                Count(ref _stalls);
                Volatile.Write(ref _outage, true);
                Events.TryEnqueue(EngineEventKind.VoiceBusStalled);
                BeginAgain();
            }
        }
    }

    // Waits for the session's first block and fixes the timing from it. Whatever comes before it was made
    // with older audio in the voice changer's history. The delay it has now stays for the whole session, so
    // a source that was stuck, or slow to start, must not begin with what was said back then.
    private bool TryAnchor(ExternalVoiceLink link)
    {
        while (link.Output.TryPeek(out var header))
        {
            if (IsCurrent(header) && (header.Marks & VoiceBlockMarks.SessionStart) != 0)
            {
                if (IsTooOld(link, header, StartSlackBlocks))
                {
                    BeginAgain();
                    break;
                }

                Volatile.Write(ref _anchored, true);
                _nextSequence = header.Sequence;
                _marginRemaining = MarginBlocks;
                _blocksWaited = 0;
                _notRespondingRaised = false;
                if (_outage)
                {
                    Volatile.Write(ref _outage, false);
                    Events.TryEnqueue(EngineEventKind.VoiceBusRecovered);
                }

                return true;
            }

            link.Output.Skip();
            Count(ref _staleBlocks);
        }

        // While muted nothing is sent, so nothing is expected back.
        if (_inputSequence > 0 && ++_blocksWaited > (link.MaxLatency.TotalSeconds + 2) * BlocksPerSecond)
        {
            if (!_notRespondingRaised)
            {
                _notRespondingRaised = true;
                Volatile.Write(ref _outage, true);
                Events.TryEnqueue(EngineEventKind.VoiceBusNotResponding);
            }

            // What it was sent is of no use any more.
            _blocksWaited = 0;
            BeginAgain();
        }

        return false;
    }

    private bool TryPlay(ExternalVoiceLink link)
    {
        DropStaleAndLate(link);
        var fullBatch = link.ChunkBlocks + MarginBlocks;
        if (link.Output.Count > fullBatch + ResyncSlackBlocks)
        {
            // Far more is waiting than the timing calls for. Drop the oldest rather than keep the delay.
            while (link.Output.Count > fullBatch && link.Output.TryPeek(out var excess))
            {
                if (IsCurrent(excess))
                {
                    _nextSequence = Math.Max(_nextSequence, excess.Sequence + 1);
                }

                link.Output.Skip();
            }

            Count(ref _resyncs);
            DropStaleAndLate(link);
        }

        if (!link.Output.TryPeek(out var header) || header.Sequence != _nextSequence)
        {
            return false;
        }

        if (IsTooOld(link, header, PlaySlackBlocks))
        {
            // The microphone itself paused, as it does while the PC sleeps.
            Count(ref _resyncs);
            BeginAgain();
            return false;
        }

        link.Output.Read(_output);
        PlayBlock(header);
        return true;
    }

    private void DropStaleAndLate(ExternalVoiceLink link)
    {
        while (link.Output.TryPeek(out var header))
        {
            if (!IsCurrent(header))
            {
                Count(ref _staleBlocks);
            }
            else if (header.Sequence < _nextSequence)
            {
                Count(ref _lateBlocks);
            }
            else
            {
                return;
            }

            link.Output.Skip();
        }
    }

    private void PlayBlock(in VoiceBlockHeader header)
    {
        foreach (ref var sample in _output.AsSpan())
        {
            sample = float.IsFinite(sample) ? Math.Clamp(sample, -VoiceChain.MaxSample, VoiceChain.MaxSample) : 0f;
        }

        if (_effects.Way != VoiceWay.Untouched)
        {
            if (header.CaptureTime - _shapedUntil > MaxJitter)
            {
                _effects.ResetShape();
            }

            _effects.Shape(_output);
            _shapedUntil = header.CaptureTime + AudioClock.FromFrames(BlockFrames);
        }

        if (_missedInARow > 0)
        {
            _missedInARow = 0;
            Count(ref _gaps);
        }

        if (header.Sequence != _lastPlayed + 1 || (header.Marks & VoiceBlockMarks.SessionStart) != 0)
        {
            for (var i = 0; i < JoinFrames; i++)
            {
                var gain = (i + 1f) / JoinFrames;
                _output[i] = (_output[i] * gain) + (_lastSample * (1 - gain));
            }
        }

        _outputTime = header.CaptureTime;
        _lastPlayed = header.Sequence;
        _lastSample = _output[BlockFrames - 1];
        _nextSequence++;
        Volatile.Write(ref _latencyMilliseconds, AudioClock.ToMilliseconds(AudioClock.Now(_time) - header.CaptureTime));
        Count(ref _blocksPlayed);
    }

    // Gives up on what is on its way through the source, and lets it start over with what is said from now on.
    private void BeginAgain()
    {
        _keepWaiting = true;
        _routing.Session.Begin(AudioClock.Now(_time));
    }

    // Measured in microphone time, so that this thread being held up for a moment does not count.
    private bool IsTooOld(ExternalVoiceLink link, in VoiceBlockHeader header, int slackBlocks) =>
        _inputTime + AudioClock.FromFrames(BlockFrames) - header.CaptureTime
            > link.MaxLatency.Ticks + AudioClock.FromFrames(slackBlocks * BlockFrames);

    // Silence, with the last sample played dying away over 5 ms so that it does not click.
    private void Decay()
    {
        Array.Clear(_output);
        for (var i = 0; i < DecayFrames && _lastSample != 0f; i++)
        {
            _output[i] = _lastSample * (DecayFrames - 1 - i) / DecayFrames;
        }

        _lastSample = 0f;
    }

    private bool IsCurrent(in VoiceBlockHeader header) =>
        header.Version == VoiceBlockFormat.Version && header.Session == (uint)_session;
}
