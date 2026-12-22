using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Three devices whose clocks disagree, with the uneven packet sizes that Windows' resampler produces for
/// devices that do not run at 48 kHz.
/// </summary>
public sealed class MixedClockTests
{
    [Fact]
    public async Task FifteenMinutesOnThreeClocksRunWithoutAGlitch()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var microphone = bench.System.Capture(Microphone);
        var headphones = bench.System.Render(Headphones);
        var cable = bench.System.Render(CableInput);

        // A microphone 300 ppm fast with 10 ms packets, headphones 400 ppm slow that ask every 10 ms, and a
        // cable that asks every 20 ms.
        var clocks = new Clock[] { new(10, 1.0003), new(10, 0.9996), new(20, 1) };
        var packet = TestAudio.Constant(1000, 0.1f);
        var output = new float[2 * 1000];
        var quietest = 1f;
        var origin = AudioClock.Now(bench.Time);
        for (var now = 0.0; now < 15 * 60;)
        {
            var next = clocks.MinBy(clock => clock.NextSecond)!;
            bench.Time.Advance(TimeSpan.FromSeconds(next.NextSecond) - TimeSpan.FromTicks(AudioClock.Now(bench.Time) - origin));
            now = next.NextSecond;
            var frames = next.Tick();
            if (next == clocks[0])
            {
                microphone.Push(packet.AsSpan(0, 2 * frames), AudioClock.Now(bench.Time) - AudioClock.FromFrames(frames));
            }
            else
            {
                var block = output.AsSpan(0, 2 * frames);
                (next == clocks[1] ? headphones : cable).Pump(block);
                if (next == clocks[2] && now > 1)
                {
                    quietest = Math.Min(quietest, block[^1]);
                }
            }
        }

        var statistics = bench.Engine.GetStatistics();
        Assert.Equal(0, statistics.GlitchCount);
        Assert.Equal(0.1f, quietest, 3);

        // As the clocks slide past each other the level seen at a read moves by one packet, and no more.
        Assert.InRange(statistics.Me.MicrophoneQueue.MinLevelMilliseconds, 40, 50);
        Assert.InRange(statistics.Me.MicrophoneQueue.MaxLevelMilliseconds, 50, 65);
        Assert.InRange(statistics.Others.MicrophoneQueue.MinLevelMilliseconds, 40, 50);
        Assert.InRange(statistics.Others.MicrophoneQueue.MaxLevelMilliseconds, 50, 65);
    }

    /// <summary>A device clock: how often it ticks in real time, and how many 48 kHz frames each tick brings.</summary>
    private sealed class Clock(int periodMilliseconds, double speed)
    {
        private long _ticks;

        public double NextSecond => (_ticks + 1) * periodMilliseconds / 1000.0 / speed;

        public int Tick()
        {
            // The resampler hands over one frame less and one more in turn.
            var uneven = _ticks++ % 2 == 0 ? -1 : 1;
            return (periodMilliseconds * 48) + uneven;
        }
    }
}
