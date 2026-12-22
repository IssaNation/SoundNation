using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class OutputMixerTests
{
    private const int Block = 480;

    [Fact]
    public void APlayedSoundIsMixedAtItsGain()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out _);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.5f), gain: 0.5f);

        var output = RenderBlocks(mixer, 3);

        Assert.Equal(0.25f, TestAudio.Left(output, Block - 1), 5);
    }

    [Fact]
    public void ChannelLevelAndSendMultiply()
    {
        var mixer = CreateMixer(AudioOutputs.Others, out var parameters);
        parameters.SetLevel(EngineChannel.Sounds, 0.5f);
        parameters.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0.5f);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.8f));

        var output = RenderBlocks(mixer, 3);

        Assert.Equal(0.2f, TestAudio.Left(output, Block - 1), 5);
    }

    [Fact]
    public void ASendToTheOtherOutputDoesNotAffectThisOne()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out var parameters);
        parameters.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0f);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.5f));

        var output = RenderBlocks(mixer, 3);

        Assert.Equal(0.5f, TestAudio.Left(output, Block - 1), 5);
    }

    [Fact]
    public void MutingRampsToSilenceWithinOneBlock()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out var parameters);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.5f));
        RenderBlocks(mixer, 3);

        parameters.SetMuted(EngineChannel.Sounds, true);
        var fading = RenderBlocks(mixer, 1);
        var silent = RenderBlocks(mixer, 1);

        Assert.True(TestAudio.Left(fading, 0) is > 0.49f and < 0.5f);
        Assert.Equal(0f, TestAudio.Left(fading, Block - 1), 6);
        Assert.Equal(0f, TestAudio.Peak(silent));
    }

    [Fact]
    public void TheMicrophoneFollowsItsSendPerOutput()
    {
        var parameters = new MixerParameters();
        var meQueue = FilledQueue(0.3f);
        var othersQueue = FilledQueue(0.3f);
        var me = WithMicrophone(new OutputMixer(AudioOutputs.Me, parameters, new PeakMeter()), meQueue);
        var others = WithMicrophone(new OutputMixer(AudioOutputs.Others, parameters, new PeakMeter()), othersQueue);

        // By default the microphone goes to others only: hearing yourself is opt-in.
        Assert.Equal(0f, TestAudio.Peak(RenderBlocks(me, 3)));
        Assert.Equal(0.3f, TestAudio.Left(RenderBlocks(others, 3), Block - 1), 4);

        parameters.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1f);
        RenderBlocks(me, 1);
        Assert.Equal(0.3f, TestAudio.Left(RenderBlocks(me, 1), Block - 1), 4);
    }

    [Fact]
    public void AMicrophoneMutedBeforeTheOutputStartsIsSilentFromTheFirstBlockButStillRead()
    {
        // The Lab mutes a real microphone before it starts the engine, so that not one sample of
        // the voice reaches the cable. That relies on this.
        var parameters = new MixerParameters();
        parameters.SetMuted(EngineChannel.Microphone, true);
        var queue = FilledQueue(0.3f);
        var others = WithMicrophone(new OutputMixer(AudioOutputs.Others, parameters, new PeakMeter()), queue);

        var output = new float[2 * Block];
        for (var block = 0; block < 10; block++)
        {
            others.Render(output);
            Assert.Equal(0f, TestAudio.Peak(output));
        }

        Assert.True(queue.IsRunning);
    }

    [Fact]
    public void TheMicrophoneQueueIsReadEvenWhileItsSendIsOff()
    {
        var parameters = new MixerParameters();
        var queue = FilledQueue(0.3f);
        var me = WithMicrophone(new OutputMixer(AudioOutputs.Me, parameters, new PeakMeter()), queue);

        RenderBlocks(me, 1);

        Assert.True(queue.IsRunning);
    }

    [Fact]
    public void TheMicrophoneQueueIsLeftAloneDuringTheOutputsStartUpBurst()
    {
        var queue = FilledQueue(0.3f);
        var others = WithMicrophone(new OutputMixer(AudioOutputs.Others, new MixerParameters(), new PeakMeter(), microphoneDelayRenders: 2), queue);

        var startUp = RenderBlocks(others, 2);
        Assert.Equal(0f, TestAudio.Peak(startUp));
        Assert.False(queue.IsRunning);

        RenderBlocks(others, 1);
        Assert.True(queue.IsRunning);
    }

    [Fact]
    public void MicrophoneAndSoundsAreSummed()
    {
        var parameters = new MixerParameters();
        var others = WithMicrophone(new OutputMixer(AudioOutputs.Others, parameters, new PeakMeter()), FilledQueue(0.2f));
        Play(others, 1, TestAudio.ConstantClip(48000, 0.3f));

        var output = RenderBlocks(others, 3);

        Assert.Equal(0.5f, TestAudio.Left(output, Block - 1), 4);
    }

    [Fact]
    public void OverlappingLoudSoundsAreLimited()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out _);
        for (var i = 1; i <= 10; i++)
        {
            Play(mixer, i, TestAudio.ConstantClip(48000, 0.5f));
        }

        var output = RenderBlocks(mixer, 10);

        Assert.True(TestAudio.Peak(output) <= PeakLimiter.DefaultCeiling);
        Assert.True(mixer.LimiterGain < 0.2f);
    }

    [Fact]
    public void TheMeterShowsThePeakOfWhatWasSent()
    {
        var meter = new PeakMeter();
        var mixer = new OutputMixer(AudioOutputs.Me, new MixerParameters(), meter);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.25f));

        RenderBlocks(mixer, 3);

        Assert.Equal(0.25f, meter.Peak, 4);
        Assert.Equal(0.25f, meter.TakeMaxPeak(), 4);
        Assert.Equal(0f, meter.TakeMaxPeak());
    }

    [Fact]
    public void ABlockLargerThanTheMaximumIsMixedInPiecesWithoutASeam()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out _);
        var clip = SoundClip.FromInterleavedStereo(TestAudio.Ramp(20000));
        RenderBlocks(mixer, 1);
        Play(mixer, 1, clip, gain: 0.0001f);

        var output = new float[2 * (OutputMixer.MaxBlockFrames + 1000)];
        mixer.Render(output);

        // Past the fade-in each frame is the previous one plus the clip's step.
        for (var frame = VoicePool.FadeInFrames + 1; frame < output.Length / 2; frame++)
        {
            Assert.Equal(0.0001f, TestAudio.Left(output, frame) - TestAudio.Left(output, frame - 1), 5);
        }
    }

    [Fact]
    public void ASwitchedMicrophoneQueueFadesOutBeforeTheNextOneIsRead()
    {
        var others = WithMicrophone(new OutputMixer(AudioOutputs.Others, new MixerParameters(), new PeakMeter()), FilledQueue(0.5f));
        RenderBlocks(others, 3);

        others.SetMicrophone(null);
        var fading = RenderBlocks(others, 1);
        Assert.InRange(TestAudio.Left(fading, 0), 0.45f, 0.5f);
        Assert.Equal(0f, TestAudio.Left(fading, Block - 1));

        others.SetMicrophone(FilledQueue(0.25f));
        Assert.Equal(0.25f, TestAudio.Left(RenderBlocks(others, 3), Block - 1), 4);
    }

    [Fact]
    public void AnOutputThatClosesFadesToSilence()
    {
        var mixer = CreateMixer(AudioOutputs.Me, out _);
        Play(mixer, 1, TestAudio.ConstantClip(48000, 0.5f));
        RenderBlocks(mixer, 3);

        mixer.FadeOutForClosing();
        var fading = RenderBlocks(mixer, 1);

        Assert.InRange(TestAudio.Left(fading, 0), 0.49f, 0.5f);
        Assert.Equal(0f, TestAudio.Left(fading, Block - 1));
        Assert.Equal(0f, TestAudio.Peak(RenderBlocks(mixer, 1)));
    }

    [Fact]
    public void TheLimiterLetsGoAfterASoundHasEnded()
    {
        // With nothing to mix the limiter is skipped, but not before its gain is back at 1.
        var mixer = CreateMixer(AudioOutputs.Me, out _);
        Play(mixer, 1, TestAudio.ConstantClip(4800, 4f));
        RenderBlocks(mixer, 5);
        Assert.True(mixer.LimiterGain < 0.5f);

        RenderBlocks(mixer, 200);

        Assert.Equal(1f, mixer.LimiterGain, 3);
    }

    [Fact]
    public void RenderingAllocatesNothingWhateverPlays()
    {
        var parameters = new MixerParameters();
        var session = new VoiceSession();
        var ring = new AudioRingBuffer(30000);
        var queue = new DriftCorrector(ring, 1440, OutputMixer.MaxBlockFrames, session: session);
        var mixer = WithMicrophone(new OutputMixer(AudioOutputs.Others, parameters, new PeakMeter()), queue);
        var clip = TestAudio.ConstantClip(700, 0.1f);
        var packet = TestAudio.Constant(Block, 0.1f);
        var output = new float[2 * Block];

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                var voice = mixer.Voices[i % 4];
                if (!voice.IsActive)
                {
                    voice.Begin(clip, 0.1f, loop: i % 8 == 0);
                }

                if (i % 40 == 0)
                {
                    voice.Stop(100);
                    session.Begin(i);
                    ring.MarkSession(session.Id);
                    parameters.SetMuted(EngineChannel.Microphone, i % 80 == 0);
                }

                ring.Write(packet);
                mixer.Render(output);
            }
        });

        Assert.Equal(0, allocated);
    }

    private static OutputMixer CreateMixer(AudioOutputs output, out MixerParameters parameters)
    {
        parameters = new MixerParameters();
        return new OutputMixer(output, parameters, new PeakMeter());
    }

    private static OutputMixer WithMicrophone(OutputMixer mixer, DriftCorrector queue)
    {
        mixer.SetMicrophone(queue);
        return mixer;
    }

    private static void Play(OutputMixer mixer, int slot, SoundClip clip, float gain = 1f) =>
        mixer.Voices[slot].Begin(clip, gain, loop: false);

    private static float[] RenderBlocks(OutputMixer mixer, int blocks)
    {
        var output = new float[2 * Block];
        for (var i = 0; i < blocks; i++)
        {
            mixer.Render(output);
        }

        return output;
    }

    private static DriftCorrector FilledQueue(float value)
    {
        var ring = new AudioRingBuffer(60000);
        ring.Write(TestAudio.Constant(50000, value));
        return new DriftCorrector(ring, 48000, OutputMixer.MaxBlockFrames);
    }
}
