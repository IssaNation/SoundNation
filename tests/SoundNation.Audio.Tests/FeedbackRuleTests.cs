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
    public async Task DevicesWithoutANameAreNotTakenForTheSame()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.DeviceName = null;
        bench.CableFarEnd.DeviceName = null;

        await bench.StartAsync(FarEndAsMicrophone);

        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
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
}
