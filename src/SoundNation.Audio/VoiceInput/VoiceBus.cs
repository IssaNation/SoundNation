using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// Turns microphone packets into the voice others hear and writes it into one queue per output: either the
/// microphone as it is, or what an <see cref="IExternalVoiceTransport"/> makes of it.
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
/// there on: a block that misses its time is dropped, not played late.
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
    private const float MaxSample = 4f;

    // How far a packet's capture time may lie from now and still be believed.
    private const long MaxPacketAge = 2 * AudioClock.TicksPerSecond;
    private const long MaxPacketLead = AudioClock.TicksPerSecond / 20;

    private readonly VoiceRouting _routing;
    private readonly MixerParameters _parameters;
    private readonly PeakMeter _meter;
    private readonly TimeProvider _time;
    private readonly AudioRingBuffer?[] _targets = new AudioRingBuffer?[2];

    private readonly float[] _input = new float[BlockFrames];
    private readonly float[] _output = new float[BlockFrames];
    private readonly float[] _stereo = new float[BlockFrames * Channels];
    private int _inputFill;
    private long _inputTime;

    // The voice session.
    private int _session;
    private bool _discarding;

    // The external source within the session.
    private ExternalVoiceLink? _link;
    private long _inputSequence;
    private bool _sessionStartSent;
    private bool _inputGap;
    private int _blocksWaited;
    private bool _anchored;
    private int _marginRemaining;
    private long _nextSequence;
    private long _lastPlayed;
    private int _missedInARow;
    private float _lastSample;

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

    public VoiceBus(VoiceRouting routing, MixerParameters parameters, PeakMeter meter, TimeProvider time)
    {
        _routing = routing;
        _parameters = parameters;
        _meter = meter;
        _time = time;
    }

    /// <summary>Gets what happened to the external source, for the control side to pass on.</summary>
    public SpscQueue<EngineEventKind> Events { get; } = new(64);

    /// <summary>Sets the queue that carries the voice to one output, or <see langword="null"/> for none. Control side.</summary>
    /// <param name="output">0 for me, 1 for others.</param>
    /// <param name="ring">The queue. This bus becomes its only writer.</param>
    public void SetTarget(int output, AudioRingBuffer? ring) => Volatile.Write(ref _targets[output], ring);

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
            _discarding = true;
            StartSession();
        }

        if (_discarding)
        {
            packet = DropOlderThanSession(packet, ref captureTime, captureTimeValid);
        }

        if (packet.IsEmpty)
        {
            return 0;
        }

        return _routing.Source switch
        {
            VoiceSource.Microphone => Write(packet),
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

    private static void Count(ref long counter) => Volatile.Write(ref counter, counter + 1);

    private void StartSession()
    {
        _inputFill = 0;
        _inputSequence = 0;
        _sessionStartSent = false;
        _inputGap = false;
        _blocksWaited = 0;
        Volatile.Write(ref _anchored, false);
        _missedInARow = 0;
        _lastSample = 0f;
    }

    // What the microphone recorded before the session began can still be on its way: in the rest of a
    // packet, or in several packets when this thread was held up.
    private ReadOnlySpan<float> DropOlderThanSession(ReadOnlySpan<float> packet, scoped ref long captureTime, bool captureTimeValid)
    {
        var age = AudioClock.Now(_time) - captureTime;
        if (!captureTimeValid || age is > MaxPacketAge or < -MaxPacketLead)
        {
            // Without a usable time, drop the packet that was being recorded when the session began.
            _discarding = false;
            return [];
        }

        var frames = packet.Length / Channels;
        var older = (int)Math.Clamp(AudioClock.ToFrames(_routing.Session.StartedAt - captureTime), 0, frames);
        _discarding = older == frames;
        captureTime += AudioClock.FromFrames(older);
        return packet[(older * Channels)..];
    }

    private int Write(ReadOnlySpan<float> samples)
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
                ring.MarkSession(_session);
            }

            dropped += frames - ring.Write(samples);
        }

        _meter.Update(PeakMeter.PeakOf(samples), frames);
        return dropped;
    }

    private int ProcessExternal(ReadOnlySpan<float> packet, long captureTime)
    {
        var link = _routing.Link;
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
            for (var i = 0; i < BlockFrames; i++)
            {
                _stereo[i * Channels] = _output[i];
                _stereo[(i * Channels) + 1] = _output[i];
            }

            dropped += Write(_stereo);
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
            Count(ref _missingBlocks);
            _nextSequence++;
            if (++_missedInARow == StallBlocks)
            {
                Stall();
            }
        }
    }

    // Waits for the session's first block and fixes the timing from it. Whatever comes before it was made
    // with older audio in the voice changer's history.
    private bool TryAnchor(ExternalVoiceLink link)
    {
        while (link.Output.TryPeek(out var header))
        {
            if (IsCurrent(header) && (header.Marks & VoiceBlockMarks.SessionStart) != 0)
            {
                Volatile.Write(ref _anchored, true);
                _nextSequence = header.Sequence;
                _marginRemaining = MarginBlocks;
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
        if (_inputSequence > 0
            && ++_blocksWaited > (link.MaxLatency.TotalSeconds + 2) * BlocksPerSecond
            && !_notRespondingRaised)
        {
            _notRespondingRaised = true;
            Volatile.Write(ref _outage, true);
            Events.TryEnqueue(EngineEventKind.VoiceBusNotResponding);
        }

        return false;
    }

    private bool TryPlay(ExternalVoiceLink link)
    {
        var fullBatch = link.ChunkBlocks + MarginBlocks;
        if (link.Output.Count > fullBatch + ResyncSlackBlocks)
        {
            // Far more is waiting than the timing calls for. Drop the oldest rather than keep the delay.
            while (link.Output.Count > fullBatch && link.Output.TryPeek(out var excess))
            {
                _nextSequence = Math.Max(_nextSequence, excess.Sequence + 1);
                link.Output.Skip();
            }

            Count(ref _resyncs);
        }

        while (link.Output.TryPeek(out var header))
        {
            if (!IsCurrent(header))
            {
                link.Output.Skip();
                Count(ref _staleBlocks);
            }
            else if (header.Sequence < _nextSequence)
            {
                link.Output.Skip();
                Count(ref _lateBlocks);
            }
            else if (header.Sequence > _nextSequence)
            {
                return false;
            }
            else
            {
                link.Output.Read(_output);
                PlayBlock(header);
                return true;
            }
        }

        return false;
    }

    private void PlayBlock(in VoiceBlockHeader header)
    {
        foreach (ref var sample in _output.AsSpan())
        {
            sample = float.IsFinite(sample) ? Math.Clamp(sample, -MaxSample, MaxSample) : 0f;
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

        _lastPlayed = header.Sequence;
        _lastSample = _output[BlockFrames - 1];
        _nextSequence++;
        Volatile.Write(ref _latencyMilliseconds, AudioClock.ToMilliseconds(AudioClock.Now(_time) - header.CaptureTime));
        Count(ref _blocksPlayed);
    }

    private void Stall()
    {
        Count(ref _stalls);
        Volatile.Write(ref _outage, true);
        Events.TryEnqueue(EngineEventKind.VoiceBusStalled);
        _routing.Session.Begin(AudioClock.Now(_time));
    }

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
