using NAudio.CoreAudioApi;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The far end of the cable that others hear is refused as the microphone.
/// </summary>
public sealed class FeedbackRuleTests
{
    private static readonly AudioEngineConfiguration FarEndAsMicrophone = Configuration with { Microphone = EndpointSelection.Device(CableOutput) };

    [Fact]
    public async Task TheFarEndIsNeverOpened()
    {
        await using var bench = new EngineBench();

        await bench.StartAsync(FarEndAsMicrophone);

        Assert.Equal(EndpointState.Blocked, bench.StateOf(EndpointRole.Microphone));
        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Empty(bench.System.StreamsOf(CableOutput));
    }

    [Fact]
    public async Task TheFarEndIsRefusedAlsoWhileTheCableIsAbsent()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.IsActive = false;

        await bench.StartAsync(FarEndAsMicrophone);

        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AnApprovedPairIsUsedButOnlyThatPair()
    {
        await using var bench = new EngineBench();
        bench.System.Add(new FakeEndpoint("cable-16", "CABLE In 16ch (Virtual Cable)", "Virtual Cable", AudioDeviceDirection.Render));
        await bench.StartAsync(FarEndAsMicrophone with { AllowMicrophoneFromOthersDevice = new DevicePair(CableOutput, CableInput) });
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));

        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.Device("cable-16"), TestContext.Current.CancellationToken);
        await bench.SettleAsync();

        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task NothingIsHeardWhenOthersSwitchesToTheRunningMicrophonesOwnDevice()
    {
        await using var bench = new EngineBench();
        bench.System.Add(new FakeEndpoint("speakers", "Speakers", "Speakers", AudioDeviceDirection.Render));
        await bench.StartAsync(FarEndAsMicrophone with { Others = EndpointSelection.Device("speakers") });
        var microphone = bench.System.Capture(CableOutput);
        var gate = bench.CableFarEnd.DescribeGate;
        var time = 0L;
        void Speak()
        {
            bench.Time.Advance(TimeSpan.FromMilliseconds(10));
            microphone.Push(TestAudio.Constant(Block, 0.5f), time = Realtime.AudioClock.Now(bench.Time));
        }

        for (var i = 0; i < 30; i++)
        {
            Speak();
            bench.System.Render("speakers").Pump();
        }

        Assert.Equal(0.5f, bench.System.Render("speakers").Pump()[^1], 2);

        // The microphone's own check hangs, so it stays open while the new output is already in use.
        gate.Hang();
        var select = bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.Device(CableInput), TestContext.Current.CancellationToken);
        await select;
        Assert.True(microphone.IsRunning);
        for (var i = 0; i < 50; i++)
        {
            Speak();
            Assert.Equal(0f, TestAudio.Peak(bench.System.Render(CableInput).Pump()));
        }

        gate.Release();
        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Microphone) == EndpointState.Blocked, "The microphone was not closed.");
        Assert.True(microphone.IsDisposed);
    }

    [Fact]
    public async Task ItIsCheckedAgainWhenADeviceIsRenamed()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.DeviceName = "Something else";
        await bench.StartAsync(FarEndAsMicrophone);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));

        bench.CableDevice.DeviceName = "Virtual Cable";
        bench.System.RaiseChanged(CableInput);
        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(500));

        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task ANameThatWindowsLearnsLaterCounts()
    {
        // The microphone was opened, and others selected, while its device had no name yet.
        await using var bench = new EngineBench();
        var cancellation = TestContext.Current.CancellationToken;
        bench.CableFarEnd.DeviceName = null;
        await bench.StartAsync(FarEndAsMicrophone with { Others = EndpointSelection.None });
        bench.CableFarEnd.DeviceName = "Virtual Cable";
        bench.CableFarEnd.DescribeGate.Hang();
        try
        {
            await bench.Engine.SelectEndpointAsync(EndpointRole.Others, Configuration.Others, cancellation);
            await WaitUntilAsync(() => bench.CableFarEnd.DescribeGate.IsBlocking, "The microphone was not checked.");

            Assert.True(bench.System.Capture(CableOutput).IsRunning);
            Assert.Equal(0f, HeardWhileSpeaking(bench, CableOutput));
        }
        finally
        {
            bench.CableFarEnd.DescribeGate.Release();
        }

        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Microphone) == EndpointState.Blocked, "The microphone was not closed.");
    }

    [Theory]
    [InlineData(CableInput)]
    [InlineData(Microphone)]
    public async Task OthersHearNoVoiceUntilAChangedDeviceHasBeenCheckedAgain(string changed)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        Assert.Equal(0.5f, bench.Run(50, voice: 0.5f)[^1], 3);

        var gate = (changed == Microphone ? bench.MicrophoneDevice : bench.CableDevice).DescribeGate;
        gate.Hang();
        try
        {
            bench.System.RaiseChanged(changed);
            bench.Tick(0.5f);
            Assert.Equal(0f, TestAudio.Peak(bench.Run(20, voice: 0.5f)));
        }
        finally
        {
            gate.Release();
        }

        // It was something harmless. The check does not wait for the time that further changes are given.
        await bench.SettleAsync();
        Assert.Equal(0.5f, bench.Run(10, voice: 0.5f)[^1], 3);
        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(500));
        Assert.Equal(EndpointProblem.None, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Equal(3, bench.System.OpenCalls);
    }

    [Fact]
    public async Task AChangeDuringTheCheckMakesItsAnswerWorthless()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.DeviceName = "Something else";
        await bench.StartAsync(FarEndAsMicrophone);
        bench.CableDevice.DescribeGate.Hang();
        try
        {
            bench.Engine.RetryEndpoint(EndpointRole.Microphone);
            await WaitUntilAsync(() => bench.CableDevice.DescribeGate.IsBlocking, "The microphone was not checked.");
            bench.CableDevice.DeviceName = "Virtual Cable";
            bench.CableFarEnd.DescribeGate.Hang();
            bench.System.RaiseChanged(CableInput);
            bench.CableDevice.DescribeGate.Release();
            await WaitUntilAsync(() => bench.CableFarEnd.DescribeGate.IsBlocking, "The microphone was not checked again.");

            Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
            Assert.Equal(0f, HeardWhileSpeaking(bench, CableOutput, ticks: 20));
        }
        finally
        {
            bench.CableDevice.DescribeGate.Release();
            bench.CableFarEnd.DescribeGate.Release();
        }

        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(500));
        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AMicrophoneWhoseCheckGetsNoAnswerSaysThatOthersDoNotHearIt()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync(Configuration with { Others = EndpointSelection.None });
        bench.MicrophoneDevice.DescribeGate.Hang();
        try
        {
            await bench.Engine.SelectEndpointAsync(EndpointRole.Others, Configuration.Others, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => bench.MicrophoneDevice.DescribeGate.IsBlocking, "The microphone was not checked.");
            await WaitUntilAsync(
                () =>
                {
                    bench.Time.Advance(TimeSpan.FromSeconds(1));
                    return bench.ProblemOf(EndpointRole.Microphone) == EndpointProblem.FeedbackUnchecked;
                },
                "The microphone did not say that its check got no answer.");

            Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
            Assert.Equal(0f, HeardWhileSpeaking(bench, Microphone));
        }
        finally
        {
            bench.MicrophoneDevice.DescribeGate.Release();
        }

        // The answer that came too late shows that Windows answers again.
        await WaitUntilAsync(() => bench.ProblemOf(EndpointRole.Microphone) == EndpointProblem.None, "It was not checked again.");
        Assert.Equal(0.5f, HeardWhileSpeaking(bench, Microphone), 3);
        Assert.Equal(3, bench.System.OpenCalls);
    }

    [Fact]
    public async Task AMicrophoneWhoseCheckFailsSaysSoAndIsCheckedAgain()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.System.ServiceError = new FakeAudioException(Endpoints.EndpointErrors.ServiceNotRunning);

        bench.System.RaiseChanged(CableInput);
        await bench.SettleAsync();
        var status = bench.Engine.GetEndpointStatus(EndpointRole.Microphone);
        Assert.Equal((EndpointState.Running, EndpointProblem.FeedbackUnchecked), (status.State, status.Problem));
        Assert.Equal(TimeSpan.FromSeconds(0.5), status.NextRetryAt - bench.Time.GetUtcNow());
        Assert.Equal(0f, HeardWhileSpeaking(bench, Microphone, ticks: 20));

        bench.System.ServiceError = null;
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(EndpointProblem.None, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Equal(0.5f, HeardWhileSpeaking(bench, Microphone), 3);
        Assert.Equal(3, bench.System.OpenCalls);
    }

    [Fact]
    public async Task AnOthersOutputThatWindowsCannotDescribeCountsAsUnknownUntilItCan()
    {
        // Nothing says that this is the far end of the cable until the cable can be described, and Windows
        // does not report when that is.
        await using var bench = new EngineBench();
        bench.System.Remove(CableInput);
        await bench.StartAsync(FarEndAsMicrophone);
        Assert.Equal(
            (EndpointState.Running, EndpointProblem.FeedbackUnchecked),
            (bench.StateOf(EndpointRole.Microphone), bench.ProblemOf(EndpointRole.Microphone)));

        bench.CableFarEnd.DescribeGate.Hang();
        try
        {
            bench.System.Add(bench.CableDevice);
            bench.Engine.RetryEndpoint(EndpointRole.Others);
            await WaitUntilAsync(() => bench.StateOf(EndpointRole.Others) == EndpointState.Running, "Others did not open.");
            await WaitUntilAsync(() => bench.CableFarEnd.DescribeGate.IsBlocking, "The microphone was not checked again.");
            Assert.Equal(0f, HeardWhileSpeaking(bench, CableOutput));
        }
        finally
        {
            bench.CableFarEnd.DescribeGate.Release();
        }

        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Microphone) == EndpointState.Blocked, "The microphone was not closed.");
        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AnOthersOutputThatCanBeDescribedLaterIsNoticedWithoutItOpening()
    {
        await using var bench = new EngineBench();
        bench.System.Remove(CableInput);
        await bench.StartAsync(FarEndAsMicrophone);

        bench.CableDevice.OpenError = new FakeAudioException(Endpoints.EndpointErrors.DeviceInUse);
        bench.System.Add(bench.CableDevice);
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherOthersOutputDoesNotTryAMicrophoneAgainThatHung(bool cleared)
    {
        // Each try can leave a thread stuck in the driver.
        await using var bench = new EngineBench();
        bench.System.Add(new FakeEndpoint("speakers", "Speakers", "Speakers", AudioDeviceDirection.Render));
        bench.MicrophoneDevice.OpenGate.Hang();
        try
        {
            var start = bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => bench.MicrophoneDevice.OpenGate.IsBlocking, "The microphone was not opened.");
            await WaitUntilAsync(
                () => bench.StateOf(EndpointRole.Me) == EndpointState.Running && bench.StateOf(EndpointRole.Others) == EndpointState.Running,
                "The outputs were not opened.");
            bench.Time.Advance(Endpoints.EndpointController.CallLimit);
            await start;
            await bench.SettleAsync();
            Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Microphone));
            Assert.Equal(3, bench.System.OpenCalls);

            await bench.Engine.SelectEndpointAsync(
                EndpointRole.Others, cleared ? EndpointSelection.None : EndpointSelection.Device("speakers"), TestContext.Current.CancellationToken);
            await bench.SettleAsync();

            Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Microphone));
            Assert.Equal(cleared ? 3 : 4, bench.System.OpenCalls);
        }
        finally
        {
            bench.MicrophoneDevice.OpenGate.Release();
        }
    }

    [Fact]
    public void EveryPropertyThatTheRuleReadsIsWatched()
    {
        Assert.True(Wasapi.EndpointReader.IsDescribedBy(PropertyKeys.PKEY_DeviceInterface_FriendlyName));
        Assert.True(Wasapi.EndpointReader.IsDescribedBy(PropertyKeys.PKEY_Device_FriendlyName));
        Assert.False(Wasapi.EndpointReader.IsDescribedBy(PropertyKeys.PKEY_AudioEndpoint_GUID));
    }

    [Fact]
    public async Task ADeviceWithoutANameIsNeitherRefusedNorTrusted()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.DeviceName = " ";

        await bench.StartAsync(FarEndAsMicrophone);

        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
        Assert.Equal(EndpointProblem.FeedbackUnchecked, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Equal(0f, HeardWhileSpeaking(bench, CableOutput));

        // Windows can fill in the name without saying so.
        bench.CableDevice.DeviceName = "Virtual Cable";
        await bench.AdvanceAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AnOthersOutputThatOpensAgainIsCheckedBeforeItGetsTheVoice()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        Assert.NotEqual(0f, HeardWhileSpeaking(bench, Microphone));

        // It comes back as the microphone's own device, and Windows does not mention that.
        bench.CableDevice.DeviceName = bench.MicrophoneDevice.DeviceName;
        bench.MicrophoneDevice.DescribeGate.Hang();
        try
        {
            bench.System.Render(CableInput).Lose();
            await bench.SettleAsync();
            Assert.Equal(EndpointState.Waiting, bench.StateOf(EndpointRole.Others));
            bench.Time.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => bench.StateOf(EndpointRole.Others) == EndpointState.Running, "The output did not come back.");

            Assert.True(bench.System.Capture(Microphone).IsRunning);
            Assert.Equal(0f, HeardWhileSpeaking(bench, Microphone));
        }
        finally
        {
            bench.MicrophoneDevice.DescribeGate.Release();
        }

        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Microphone) == EndpointState.Blocked, "The microphone was not closed.");
    }

    [Fact]
    public async Task TheFarEndIsNotOpenedWhenTheOthersOutputOpensDuringItsCheck()
    {
        await using var bench = new EngineBench();
        bench.CableFarEnd.DescribeGate.Hang();
        var start = bench.Engine.StartAsync(FarEndAsMicrophone, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => bench.CableFarEnd.DescribeGate.IsBlocking, "The microphone was not checked.");
        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Others) == EndpointState.Running, "The others output waited.");

        bench.CableFarEnd.DescribeGate.Release();
        await start;

        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Empty(bench.System.StreamsOf(CableOutput));
    }

    [Fact]
    public async Task TheMicrophoneRecoversOnceThereIsNoOthersOutput()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync(FarEndAsMicrophone);
        Assert.Equal(EndpointProblem.FeedbackLoop, bench.ProblemOf(EndpointRole.Microphone));

        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.None, TestContext.Current.CancellationToken);
        await bench.SettleAsync();

        Assert.Equal((EndpointState.Running, EndpointProblem.None), (bench.StateOf(EndpointRole.Microphone), bench.ProblemOf(EndpointRole.Microphone)));
    }

    [Fact]
    public async Task TheMicrophoneRecoversOnceOthersMovesAway()
    {
        await using var bench = new EngineBench();
        bench.System.Add(new FakeEndpoint("speakers", "Speakers", "Speakers", AudioDeviceDirection.Render));
        await bench.StartAsync(FarEndAsMicrophone);

        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.Device("speakers"), TestContext.Current.CancellationToken);
        await bench.SettleAsync();

        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
    }

    // The loudest that others hear, after the first 10 ms in which what played before dies away.
    private static float HeardWhileSpeaking(EngineBench bench, string microphoneId, int ticks = 50)
    {
        var microphone = bench.System.Capture(microphoneId);
        var others = bench.System.Render(CableInput);
        var heard = 0f;
        for (var i = 0; i < ticks; i++)
        {
            var recordedFrom = Realtime.AudioClock.Now(bench.Time);
            bench.Time.Advance(TimeSpan.FromMilliseconds(10));
            microphone.Push(TestAudio.Constant(Block, 0.5f), recordedFrom);
            var block = others.Pump();
            heard = i == 0 ? 0f : Math.Max(heard, TestAudio.Peak(block));
        }

        return heard;
    }
}
