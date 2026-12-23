using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// A voice bus with effects and the queue to others, on a clock that counts in recorded frames. The external source answers at once
/// with what it got.
/// </summary>
internal sealed class VoiceBusRig
{
    private static readonly long Origin = AudioClock.Now(new FakeTimeProvider());

    private readonly FakeTimeProvider _time = new();
    private readonly VoiceBus _bus;
    private readonly ExternalVoiceLink? _link;
    private readonly float[] _block = new float[VoiceBlockFormat.FrameCount];

    public VoiceBusRig(VoiceEffects effects, bool external = false, long startFrame = 0)
    {
        Parameters = new MixerParameters(Routing.Session, _time);
        Routing.Effects = new VoiceChainValues(effects);
        if (external)
        {
            _link = new ExternalVoiceLink(Routing.Session, epoch: 0, VoiceBlockFormat.FrameCount, TimeSpan.FromMilliseconds(100));
            Routing.Link = _link;
            Routing.Source = VoiceSource.External;
        }

        _bus = new VoiceBus(
            Routing,
            Parameters,
            new PeakMeter(),
            _time,
            epoch: 0,
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(250),
            new VoiceChain(new LeakySuppressor(), new PeakMeter()));
        _bus.SetTarget(1, Ring);
        AdvanceTo(startFrame);
        BeginSession();
    }

    public VoiceRouting Routing { get; } = new();

    public MixerParameters Parameters { get; }

    public AudioRingBuffer Ring { get; } = new(1_000_000);

    /// <summary>When a frame was recorded.</summary>
    public static long TimeOf(long frame) => Origin + AudioClock.FromFrames(frame);

    /// <summary>Lets the time go on until a frame is about to be recorded. It never goes back.</summary>
    public void AdvanceTo(long frame) => _time.Advance(TimeSpan.FromTicks(Math.Max(0, TimeOf(frame) - AudioClock.Now(_time))));

    public void BeginSession() => Routing.Session.Begin(AudioClock.Now(_time));

    /// <summary>Changes the effects as the engine does.</summary>
    public void SetEffects(VoiceEffects effects)
    {
        var before = Routing.Effects.Way;
        Routing.Effects = new VoiceChainValues(effects);
        if (Routing.Effects.Way != before)
        {
            BeginSession();
        }
    }

    public void Push(ReadOnlySpan<float> interleaved, long captureTime, bool timed = true)
    {
        _bus.Process(interleaved, captureTime, timed);
        while (_link?.TryReadInput(out var header, _block) == true)
        {
            _link.TryWriteOutput(header, _block);
        }
    }

    /// <summary>Takes everything that others can still get: what was written in the current session.</summary>
    public (float[] Samples, long[] Times) TakeHeard()
    {
        if (!Ring.TryEnterSession(Routing.Session.Id))
        {
            return ([], []);
        }

        var times = new long[Ring.AvailableToRead];
        var samples = new float[times.Length * 2];
        Ring.Read(samples, times);
        return (samples, times);
    }
}
