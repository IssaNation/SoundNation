using System.Collections.Concurrent;
using System.Diagnostics;
using SoundNation.Audio;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceChanging;
using SoundNation.Audio.VoiceInput;

namespace SoundNation.Lab;

/// <summary>
/// Speaks a recording through the app's own voice bus and a voice changer, at the speed at which a microphone would.
/// </summary>
/// <param name="Output">What others would hear. The first of it is as old as the bus's delay.</param>
/// <param name="ComputeMilliseconds">How long the engine took for each piece, sorted.</param>
/// <param name="RoundTripMilliseconds">The same with the way there and back, sorted.</param>
/// <param name="Bus">What the bus counted.</param>
internal sealed record VoiceChangerRun(SoundClip Output, double[] ComputeMilliseconds, double[] RoundTripMilliseconds, VoiceBusStatistics Bus)
{
    private const int PacketFrames = VoiceBlockFormat.FrameCount;
    private const int Channels = AudioEngineFormat.ChannelCount;

    private static readonly TimeSpan PacketTime = TimeSpan.FromMilliseconds(10);

    /// <param name="input">The recording.</param>
    /// <param name="times">How often it is spoken.</param>
    /// <param name="changer">The voice changer. It is ready.</param>
    /// <param name="timing">Its timing.</param>
    /// <param name="cancel">Ends it early.</param>
    public static async Task<VoiceChangerRun> SpeakAsync(SoundClip input, int times, VoiceChanger changer, VoiceChangerTiming timing, ConsoleCancel cancel)
    {
        var compute = new ConcurrentQueue<double>();
        var roundTrip = new ConcurrentQueue<double>();
        changer.PieceChanged = (engine, all) =>
        {
            compute.Enqueue(engine.TotalMilliseconds);
            roundTrip.Enqueue(all.TotalMilliseconds);
        };

        var time = TimeProvider.System;
        var routing = new VoiceRouting { Source = VoiceSource.External };
        var ring = new AudioRingBuffer(AudioEngineFormat.SampleRate);
        var bus = new VoiceBus(routing, new MixerParameters(routing.Session, time), new PeakMeter(), time, epoch: 0, TimeSpan.Zero, TimeSpan.Zero);
        bus.SetTarget(1, ring);
        var host = new ExternalVoiceHost(routing, time);
        await host.SwitchAsync(changer, epoch: 0).ConfigureAwait(false);

        var samples = input.ToArray();

        // Silence follows until the last word has come out of the engine's crossfade and of the bus.
        var packets = (int)Math.Min(int.MaxValue / PacketFrames, (long)times * input.FrameCount / PacketFrames) + (int)(timing.Delay / PacketTime) + timing.Crossfade + 2;
        var output = new List<float>();
        var packet = new float[PacketFrames * Channels];
        var start = AudioClock.Now(time);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < packets && !cancel.Requested; i++)
        {
            // A packet comes when all of it was said. Windows may sleep longer than asked, and then several come at once.
            var wait = (PacketTime * (i + 1)) - watch.Elapsed;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait).ConfigureAwait(false);
            }

            for (var sample = 0; sample < packet.Length; sample++)
            {
                var at = ((long)i * packet.Length) + sample;
                packet[sample] = at < (long)times * samples.Length ? samples[at % samples.Length] : 0f;
            }

            bus.Process(packet, start + (PacketTime * i).Ticks, captureTimeValid: true);
            if (ring.TryEnterSession(routing.Session.Id))
            {
                var heard = new float[ring.AvailableToRead * Channels];
                ring.Read(heard, new long[heard.Length / Channels]);
                output.AddRange(heard);
            }
        }

        var statistics = bus.GetStatistics();
        await host.SwitchAsync(null, epoch: 0).ConfigureAwait(false);
        changer.PieceChanged = null;
        return new(SoundClip.FromInterleavedStereo([.. output]), [.. compute.Order()], [.. roundTrip.Order()], statistics);
    }
}
