using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class DriftCorrectorTests
{
    private const int Target = 1440; // 30 ms
    private const int Packet = 480;  // 10 ms, a typical device period
    private const int MaxBlock = 4096;

    [Fact]
    public void ItPlaysSilenceUntilTheQueueReachesItsTarget()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];

        ring.Write(TestAudio.Constant(Target - 1, 0.5f));
        corrector.Read(output);

        Assert.False(corrector.IsRunning);
        Assert.All(output, sample => Assert.Equal(0f, sample));
        Assert.Equal(Target - 1, ring.AvailableToRead);

        ring.Write(TestAudio.Constant(1, 0.5f));
        corrector.Read(output);

        Assert.True(corrector.IsRunning);
        Assert.Equal(0.5f, TestAudio.Left(output, Packet - 1), 3);
        Assert.Equal(0, corrector.Underruns);
    }

    [Fact]
    public void ATargetShorterThanOneBlockWaitsForAWholeBlockBeforeItStarts()
    {
        // A 5 ms target against an output that asks for 10 ms at a time. Starting at the target
        // would run dry in the same read, every time.
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, 240, MaxBlock);
        var output = new float[2 * Packet];

        ring.Write(TestAudio.Constant(Packet, 0.5f));
        corrector.Read(output);

        Assert.False(corrector.IsRunning);
        Assert.Equal(0, corrector.Underruns);

        ring.Write(TestAudio.Constant(Packet, 0.5f));
        corrector.Read(output);

        Assert.True(corrector.IsRunning);
        Assert.Equal(0, corrector.Underruns);
        Assert.Equal(0.5f, TestAudio.Left(output, Packet - 1), 3);
    }

    [Fact]
    public void AtEqualClocksItPassesAudioThroughUnchanged()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Ramp(Target));

        // A ramp is reproduced exactly by cubic interpolation at any fractional position, so the
        // output must continue the input ramp one frame behind (one frame of history).
        var next = Target;
        float? previous = null;
        for (var block = 0; block < 20; block++)
        {
            ring.Write(TestAudio.Ramp(Packet, next));
            next += Packet;
            corrector.Read(output);
            for (var frame = 0; frame < Packet; frame++)
            {
                var value = TestAudio.Left(output, frame);
                if (previous is { } before && block > 0)
                {
                    Assert.InRange(value - before, 0.98f, 1.02f);
                }

                previous = value;
            }
        }

        Assert.InRange(corrector.Ratio, 1 - 1e-6, 1 + 1e-6);
        Assert.Equal(0, corrector.Underruns);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(-500)]
    [InlineData(150)]
    [InlineData(0)]
    public void ItHoldsTheQueueNearItsTargetWhenTheClocksDrift(double captureClockPpm)
    {
        var result = Simulate(captureClockPpm, TimeSpan.FromMinutes(20), jitterSeconds: 0.002);

        Assert.Equal(0, result.Underruns);
        Assert.Equal(0, result.Resyncs);

        // Within a packet and a half of the 30 ms target, measured at each read after the first minute.
        Assert.InRange(result.MinLevelMs, 30 - 15, 30 + 1);
        Assert.InRange(result.MaxLevelMs, 30 - 1, 30 + 15);

        // On average the correction equals the clock difference. It ripples around that by a few
        // hundred ppm (under a cent of pitch) as the two devices' periods slide past each other.
        Assert.InRange(result.MeanCorrectionPpm, captureClockPpm - 30, captureClockPpm + 30);
    }

    [Fact]
    public void AnHourOfAWorstCaseDriftStaysStable()
    {
        var result = Simulate(1000, TimeSpan.FromHours(1), jitterSeconds: 0.003);

        Assert.Equal(0, result.Underruns);
        Assert.Equal(0, result.Resyncs);
        Assert.InRange(result.MinLevelMs, 14, 30);
        Assert.InRange(result.MaxLevelMs, 30, 46);
    }

    [Fact]
    public void AnOutputStallIsAbsorbedAndDrainedWithoutAGlitch()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var packet = new float[2 * Packet];
        var output = new float[2 * MaxBlock];
        ring.Write(TestAudio.Constant(Target, 0f));

        for (var i = 0; i < 1000; i++)
        {
            ring.Write(packet);
            corrector.Read(output.AsSpan(0, 2 * Packet));
        }

        // The output thread stalls for 60 ms while the microphone keeps delivering, then catches up
        // with one large read, as WASAPI does after a stall.
        for (var i = 0; i < 6; i++)
        {
            ring.Write(packet);
        }

        corrector.Read(output.AsSpan(0, 2 * Packet * 6));
        for (var i = 0; i < 6000; i++)
        {
            ring.Write(packet);
            corrector.Read(output.AsSpan(0, 2 * Packet));
        }

        Assert.Equal(0, corrector.Underruns);
        Assert.Equal(0, corrector.Resyncs);
        Assert.InRange(corrector.SmoothedLevelFrames, Target - 240, Target + 240);
    }

    [Fact]
    public void WhenTheQueueRunsDryItFadesOutAndCountsOneUnderrunOnceAudioResumes()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(Target, 0.25f));
        corrector.Read(output);

        // The microphone stops: the queue drains, then stays empty.
        var largestStep = 0f;
        var last = TestAudio.Left(output, Packet - 1);
        for (var i = 0; i < 10; i++)
        {
            corrector.Read(output);
            for (var frame = 0; frame < Packet; frame++)
            {
                largestStep = Math.Max(largestStep, Math.Abs(TestAudio.Left(output, frame) - last));
                last = TestAudio.Left(output, frame);
            }
        }

        Assert.True(largestStep < 0.002f, $"The sound was cut off with a step of {largestStep}.");
        Assert.False(corrector.IsRunning);
        Assert.All(output, sample => Assert.Equal(0f, sample));

        // Nothing has resumed, so this may be a microphone that is gone: not a glitch yet.
        Assert.Equal(0, corrector.Underruns);

        ring.Write(TestAudio.Constant(Target, 0.25f));
        corrector.Read(output);

        Assert.True(corrector.IsRunning);
        Assert.Equal(1, corrector.Underruns);
        Assert.True(TestAudio.Left(output, 0) < 0.01f, "Audio must fade back in.");
        Assert.Equal(0.25f, TestAudio.Left(output, Packet - 1), 3);
    }

    [Fact]
    public void ANewSessionSilencesTheQueueAtOnceAndDropsEverythingFromBefore()
    {
        const float Old = 0.5f;
        const float New = 0.25f;
        var session = new VoiceSession();
        session.Begin(0);
        var ring = new AudioRingBuffer(Target + 20000);
        ring.MarkSession(session.Id);
        var corrector = new DriftCorrector(ring, Target, MaxBlock, session: session);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(Target + Packet, Old));
        corrector.Read(output);
        Assert.Equal(Old, TestAudio.Left(output, Packet - 1), 3);

        // Two changes in a row, as a quick mute and unmute, before the writer has noticed either.
        session.Begin(0);
        session.Begin(0);
        ring.Write(TestAudio.Constant(5 * Packet, Old));
        corrector.Read(output);
        AssertOnlyFadesOut(output, Old);
        for (var i = 0; i < 5; i++)
        {
            corrector.Read(output);
            Assert.Equal(0f, TestAudio.Peak(output));
        }

        // The writer notices: only what it writes from here on is played.
        ring.MarkSession(session.Id);
        ring.Write(TestAudio.Constant(Target, New));
        corrector.Read(output);

        Assert.Equal(New, TestAudio.Peak(output), 3);
        Assert.Equal(0, corrector.Underruns);
        Assert.Equal(0, corrector.Resyncs);
    }

    [Fact]
    public void AnInaudibleReadKeepsTheQueueLevelWithoutPlayingAnything()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(Target, 0.5f));

        for (var i = 0; i < 1000; i++)
        {
            ring.Write(TestAudio.Constant(Packet, 0.5f));
            Assert.False(corrector.Read(output, audible: false));
        }

        Assert.Equal(0f, TestAudio.Peak(output));
        Assert.InRange(corrector.SmoothedLevelFrames, Target - 10, Target + 10);
        ring.Write(TestAudio.Constant(Packet, 0.5f));
        Assert.True(corrector.Read(output));
        Assert.Equal(0.5f, TestAudio.Left(output, Packet - 1), 3);
        Assert.Equal(0, corrector.Underruns);
    }

    [Fact]
    public void ARetiredQueueOnlyFadesOut()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(10000, 0.5f));
        corrector.Read(output);

        corrector.Retire();
        corrector.Read(output);

        AssertOnlyFadesOut(output, 0.5f);
        Assert.True(corrector.HasFadedOut);
    }

    [Fact]
    public void AQueueFarPastItsTargetIsCutBackAndCountedAsAResync()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(Target, 0f));
        corrector.Read(output);

        ring.Write(TestAudio.Constant(10000, 0f));
        corrector.Read(output);

        Assert.Equal(1, corrector.Resyncs);
        Assert.InRange(ring.AvailableToRead, Target - Packet - 4, Target);
    }

    [Fact]
    public void ASineThroughADriftingQueueComesOutWithoutGlitches()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var analyzer = new ToneAnalyzer([440]);
        var packet = new float[2 * Packet];
        var output = new float[2 * Packet];
        var phase = 0.0;

        // The microphone runs 700 ppm fast, so the corrector has to resample continuously.
        var captureStep = 1.0 / (TestAudio.Rate * (1 + 700e-6));
        var renderStep = 1.0 / TestAudio.Rate;
        double captureTime = 0, renderTime = 0.004;
        while (renderTime < 60)
        {
            if (captureTime <= renderTime)
            {
                ToneGenerator.FillSine(packet, 440, 0.0316f, ref phase);
                ring.Write(packet);
                captureTime += captureStep * Packet;
            }
            else
            {
                corrector.Read(output);
                if (corrector.IsRunning)
                {
                    analyzer.Process(output);
                }

                renderTime += renderStep * Packet;
            }
        }

        Assert.Equal(0, analyzer.Glitches);
        Assert.True(analyzer.MaxErrorRatio < 0.01, $"max prediction error {analyzer.MaxErrorRatio}");
        Assert.InRange(analyzer.ToneLevelDbfs(0), -30.2, -29.8);
        Assert.InRange(corrector.Ratio - 1, 400e-6, 1000e-6);
    }

    [Fact]
    public void ReadingDoesNotAllocate()
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var packet = TestAudio.Constant(Packet, 0.1f);
        var output = new float[2 * Packet];
        ring.Write(TestAudio.Constant(Target, 0.1f));

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                ring.Write(packet);
                corrector.Read(output);
            }
        });

        Assert.Equal(0, allocated);
    }

    // The last sample played dies away within 5 ms; nothing else is heard.
    private static void AssertOnlyFadesOut(float[] output, float from)
    {
        var fade = TestAudio.Rate * 5 / 1000;
        for (var frame = 0; frame < output.Length / 2; frame++)
        {
            var expected = frame < fade ? from * (fade - 1 - frame) / fade : 0f;
            Assert.Equal(expected, TestAudio.Left(output, frame), 2);
        }
    }

    // Two simulated clocks: the microphone delivers a packet every 10 ms of its own clock, with random
    // jitter in when it arrives, and the output reads one every 10 ms of its clock.
    private static (long Underruns, long Resyncs, double MinLevelMs, double MaxLevelMs, double MeanCorrectionPpm) Simulate(
        double captureClockPpm,
        TimeSpan duration,
        double jitterSeconds)
    {
        var ring = new AudioRingBuffer(Target + 20000);
        var corrector = new DriftCorrector(ring, Target, MaxBlock);
        var packet = new float[2 * Packet];
        var output = new float[2 * Packet];
        var random = new Random(1234);

        var capturePeriod = Packet / (TestAudio.Rate * (1 + (captureClockPpm * 1e-6)));
        var renderPeriod = (double)Packet / TestAudio.Rate;
        var nextCapture = 0.0;
        var nextRender = 0.0047;
        var captureTick = 0L;
        var end = duration.TotalSeconds;
        var settle = 60.0;
        double minLevel = double.MaxValue, maxLevel = double.MinValue;
        double correctionSum = 0;
        long correctionCount = 0;

        while (nextRender < end)
        {
            if (nextCapture <= nextRender)
            {
                ring.Write(packet);
                captureTick++;
                nextCapture = (captureTick * capturePeriod) + (random.NextDouble() * jitterSeconds);
            }
            else
            {
                if (nextRender > settle)
                {
                    var level = ring.AvailableToRead;
                    minLevel = Math.Min(minLevel, level);
                    maxLevel = Math.Max(maxLevel, level);
                    correctionSum += corrector.Ratio - 1;
                    correctionCount++;
                }

                corrector.Read(output);
                nextRender += renderPeriod;
            }
        }

        return (
            corrector.Underruns,
            corrector.Resyncs,
            AudioEngineFormat.ToMilliseconds(minLevel),
            AudioEngineFormat.ToMilliseconds(maxLevel),
            correctionSum / correctionCount * 1e6);
    }
}
