using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;
using SoundNation.Lab;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The Lab's <c>voice-effects</c>, without its files.
/// </summary>
public sealed class VoiceEffectsRunTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(480, false)]
    [InlineData(5000, false)]
    [InlineData(1, true)]
    [InlineData(480, true)]
    [InlineData(5000, true)]
    public void WhatComesOutIsAsLongAsTheSoundAndInTimeWithIt(int frames, bool noiseSuppression)
    {
        // One click at the very end, 12 dB louder afterwards.
        var samples = new float[frames * AudioEngineFormat.ChannelCount];
        samples[^2] = samples[^1] = 0.01f;
        var effects = new VoiceEffects { Gain = 12, NoiseSuppression = noiseSuppression };

        var run = VoiceEffectsRun.Process(SoundClip.FromInterleavedStereo(samples), effects, new OnlyLate());

        var output = run.Output.ToArray();
        Assert.Equal(samples.Length, output.Length);
        Assert.All(output[..^2], sample => Assert.Equal(0f, sample, 1e-6f));
        Assert.Equal(0.0398f, output[^2], 1e-4f);
        Assert.Equal(output[^2], output[^1]);
    }

    [Fact]
    public void EveryPacketIsMeasured()
    {
        var clip = SoundClip.FromInterleavedStereo(new float[48_000 * AudioEngineFormat.ChannelCount]);

        var run = VoiceEffectsRun.Process(clip, VoicePresets.Clear.Effects, new OnlyLate());

        // Two more than the sound has, for what the noise suppression holds back.
        Assert.Equal(102, run.PacketMilliseconds.Length);
        Assert.True(run.PacketMilliseconds[0] > 0);
        Assert.InRange(run.Mean, run.PacketMilliseconds[0], run.Longest);
        Assert.Equal(run.PacketMilliseconds[100], run.Percentile99);
        Assert.Equal(run.PacketMilliseconds[101], run.Longest);

        // Now and then a run is charged for a collection that another test caused: see TestAudio.AllocatedBytes. One that allocates does so
        // each time.
        var again = Enumerable.Range(0, 3).Select(_ => VoiceEffectsRun.Process(clip, VoicePresets.Clear.Effects, new OnlyLate()).AllocatedBytes);
        Assert.Equal(0, again.Append(run.AllocatedBytes).Min());
    }

    // Holds a frame back for as long as it has to, and changes nothing.
    private sealed class OnlyLate : INoiseSuppressor
    {
        private readonly Queue<float[]> _held = new([new float[INoiseSuppressor.FrameLength], new float[INoiseSuppressor.FrameLength]]);

        public void Reset()
        {
            foreach (var frame in _held)
            {
                Array.Clear(frame);
            }
        }

        public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
        {
            var frame = _held.Dequeue();
            frame.CopyTo(output);
            input.CopyTo(frame);
            _held.Enqueue(frame);
        }
    }
}
