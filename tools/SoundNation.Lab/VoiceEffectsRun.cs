using System.Diagnostics;
using SoundNation.Audio;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;

namespace SoundNation.Lab;

/// <summary>
/// Sends a sound through the app's own chain of voice effects, in packets as a microphone gives them, and measures the chain.
/// </summary>
/// <param name="Output">What came out: as long as the sound that went in, and in time with it.</param>
/// <param name="PacketMilliseconds">How long each packet took, sorted.</param>
/// <param name="AllocatedBytes">The managed memory that the packets allocated. It has to be 0.</param>
internal sealed record VoiceEffectsRun(SoundClip Output, double[] PacketMilliseconds, long AllocatedBytes)
{
    private const int PacketFrames = 480;
    private const int Channels = AudioEngineFormat.ChannelCount;

    public double Mean => PacketMilliseconds.Average();

    /// <summary>Gets the time that 99 of 100 packets kept to.</summary>
    public double Percentile99 => PacketMilliseconds[(int)Math.Ceiling(PacketMilliseconds.Length * 0.99) - 1];

    public double Longest => PacketMilliseconds[^1];

    /// <param name="input">The sound. It is not empty.</param>
    /// <param name="effects">The effects, with at least one of them on.</param>
    /// <param name="suppressor">What takes out noise.</param>
    public static VoiceEffectsRun Process(SoundClip input, VoiceEffects effects, INoiseSuppressor suppressor)
    {
        var chain = new VoiceChain(suppressor, new PeakMeter());
        chain.Begin(new VoiceChainValues(effects));

        // Whole packets, and silence after the sound until the chain has given back all of it.
        var delay = (int)AudioClock.ToFrames(chain.Delay);
        var packets = (input.FrameCount + delay + PacketFrames - 1) / PacketFrames;
        var samples = new float[packets * PacketFrames * Channels];
        input.ToArray().CopyTo(samples, 0);

        var output = new float[samples.Length];
        var ticks = new long[packets];
        var written = 0;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var packet = 0; packet < packets; packet++)
        {
            var start = Stopwatch.GetTimestamp();
            var stereo = samples.AsSpan(packet * PacketFrames * Channels, PacketFrames * Channels);
            for (var frame = 0; frame < PacketFrames;)
            {
                frame += chain.Clean(stereo, frame, AudioClock.FromFrames(packet * PacketFrames));
                chain.Shape(chain.Voice);
                foreach (var sample in chain.Voice)
                {
                    output[written++] = sample;
                    output[written++] = sample;
                }
            }

            ticks[packet] = Stopwatch.GetTimestamp() - start;
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        return new(
            SoundClip.FromInterleavedStereo(output.AsSpan(0, input.FrameCount * Channels)),
            [.. ticks.Order().Select(time => time * 1000.0 / Stopwatch.Frequency)],
            allocated);
    }
}
