using NAudio.CoreAudioApi;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Speech that is too old when it would be played is not heard, whatever held it up, and ordinary delays
/// cost nothing. The loud voice is what must not get out.
/// </summary>
public sealed class VoiceAgeTests
{
    private const float Old = 0.8f;
    private const float Now = 0.1f;

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasSaidWhileTheOthersOutputWasHeldUpIsNotHeardAfterwards(bool external)
    {
        await using var bench = await StartAsync(external);
        bench.Run(80, Now);

        // The queue fills with the beginning of this, and has no room for what is newer.
        for (var i = 0; i < 200; i++)
        {
            Speak(bench, Old);
        }

        // The last blocks that were said are still with the voice changer. They are as new as its delay of 60 ms allows.
        var heard = bench.Run(80, Now);
        var loud = heard.Count(sample => sample > Level(Now, external) + 0.001f) / (2 * Block);
        Assert.InRange(loud, 0, external ? 8 : 0);
        Assert.Equal(Level(Now, external), heard[^1], 3);
        var queue = bench.Engine.GetStatistics().Others.MicrophoneQueue;
        Assert.Equal((0L, 1L), (queue.Underruns, queue.Resyncs));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasOnItsWayWhenThePcWentToSleepIsNotHeardIfTheOutputWakesFirst(bool external)
    {
        await using var bench = await StartAsync(external);
        bench.Run(80, Old);

        bench.Time.Advance(TimeSpan.FromSeconds(10));
        var others = bench.System.Render(CableInput);
        for (var i = 0; i < 5; i++)
        {
            bench.Time.Advance(Step);
            Assert.Equal(0f, TestAudio.Peak(others.Pump()));
        }

        var heard = bench.Run(80, Now);
        Assert.InRange(TestAudio.Peak(heard), 0f, Level(Now, external) + 0.001f);
        Assert.Equal(Level(Now, external), heard[^1], 3);
    }

    [Theory]
    [InlineData(AudioClientBufferFlags.None)]
    [InlineData(AudioClientBufferFlags.TimestampError)]
    public async Task WhatTheDeviceKeptWhileTheCaptureThreadWasHeldUpIsNotHeardAfterwards(AudioClientBufferFlags flags)
    {
        await using var bench = new EngineBench { PacketFlags = flags };
        await bench.StartAsync();
        bench.Run(80, Now);

        // The device buffer holds 100 ms, and as much again is in the driver. The first packets after a second
        // are from before it, also when nothing says so.
        var recordedFrom = AudioClock.Now(bench.Time);
        bench.Time.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 20; i++)
        {
            bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, Old), recordedFrom + AudioClock.FromFrames(i * Block), flags);
        }

        var heard = bench.Run(80, Now);
        Assert.InRange(TestAudio.Peak(heard), 0f, Now + 0.001f);
        Assert.Equal(Now, heard[^1], 3);
    }

    [Theory]
    [InlineData(0, AudioClientBufferFlags.None)]
    [InlineData(250, AudioClientBufferFlags.None)]
    [InlineData(0, AudioClientBufferFlags.TimestampError)]
    public async Task PausesOfATenthOfASecondDropNothing(int driverDelay, AudioClientBufferFlags flags)
    {
        // The slowest wireless microphones take 250 ms to deliver, and say so.
        await using var bench = new EngineBench();
        await bench.StartAsync(Configuration with { Me = EndpointSelection.None, MicrophoneQueueDuration = TimeSpan.FromMilliseconds(150) });
        var microphone = bench.System.Capture(Microphone);
        var others = bench.System.Render(CableInput);
        List<long> waiting = [];
        var owed = 0;
        for (var i = 0; i < 3000; i++)
        {
            waiting.Add(AudioClock.Now(bench.Time) - (driverDelay * AudioClock.TicksPerSecond / 1000));
            bench.Time.Advance(Step);

            // Now and then one of the two threads gets no turn for around 100 ms, and then makes up for it.
            if (i % 500 is < 200 or >= 210)
            {
                waiting.ForEach(time => microphone.Push(TestAudio.Constant(Block, Now), time, flags));
                waiting.Clear();
            }

            owed++;
            if (i % 500 is < 400 or >= 408)
            {
                for (; owed > 0; owed--)
                {
                    others.Pump();
                }
            }
        }

        Assert.Equal(Now, others.Pump()[^1], 3);
        var statistics = bench.Engine.GetStatistics();
        var queue = statistics.Others.MicrophoneQueue;
        Assert.Equal((0L, 0L, 0L), (queue.Underruns, queue.Resyncs, statistics.Microphone.Overruns));
    }

    [Theory]
    [InlineData(-5000)]
    [InlineData(-400)]
    [InlineData(5000)]
    public async Task ADriverWhoseClockIsWrongIsHeardAllTheSame(int offsetMilliseconds)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var heard = 0f;
        for (var i = 0; i < 100; i++)
        {
            var recordedFrom = AudioClock.Now(bench.Time) + (offsetMilliseconds * AudioClock.TicksPerSecond / 1000);
            bench.Time.Advance(Step);
            bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, Now), recordedFrom);
            heard = bench.System.Render(CableInput).Pump()[^1];
        }

        Assert.Equal(Now, heard, 3);
        Assert.Equal(0, bench.Engine.GetStatistics().Others.MicrophoneQueue.Resyncs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APacketWithoutATimeNowAndThenCostsNothing(bool external)
    {
        await using var bench = await StartAsync(external);
        bench.Run(80, Now);
        for (var i = 0; i < 1000; i++)
        {
            bench.PacketFlags = i % 5 == 0 ? AudioClientBufferFlags.TimestampError : AudioClientBufferFlags.None;
            Assert.Equal(Level(Now, external), bench.Tick(Now)[^1], 3);
        }

        Assert.Equal(0, bench.Engine.GlitchCount);
        Assert.Equal(0, bench.Engine.GetStatistics().VoiceBus.Resyncs);
    }

    [Fact]
    public async Task MeHearsNothingFromBeforeItWasTurnedOnAndOthersNoGap()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, Now);
        for (var i = 0; i < 4; i++)
        {
            bench.Time.Advance(Step);
            bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, Old), AudioClock.Now(bench.Time) - Step.Ticks);
            bench.System.Render(CableInput).Pump();
            bench.System.Render(Headphones).Pump();
        }

        bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, 1f);

        var me = 0f;
        for (var i = 0; i < 50; i++)
        {
            Speak(bench, Now);
            Assert.NotEqual(0f, bench.System.Render(CableInput).Pump()[^1]);
            var block = bench.System.Render(Headphones).Pump();
            me = block[^1];
            Assert.InRange(TestAudio.Peak(block), 0f, Now + 0.001f);
        }

        Assert.Equal(Now, me, 3);
        Assert.Equal(0, bench.Engine.GlitchCount);
    }

    private static float Level(float voice, bool external) => external ? voice * FakeVoiceTransport.Gain : voice;

    // The microphone and the voice changer go on, and no output asks for anything.
    private static void Speak(EngineBench bench, float voice)
    {
        var recordedFrom = AudioClock.Now(bench.Time);
        bench.Time.Advance(Step);
        bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, voice), recordedFrom, bench.PacketFlags);
        bench.AfterMicrophone?.Invoke();
    }

    private static async Task<EngineBench> StartAsync(bool external)
    {
        var transport = new FakeVoiceTransport { Delay = TimeSpan.FromMilliseconds(100) };
        var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });
        return bench;
    }
}
