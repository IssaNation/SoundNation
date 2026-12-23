using SoundNation.Audio.Endpoints;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Devices that are unplugged, plugged in, taken by other programs or refuse to answer, each on its own.
/// </summary>
public sealed class EndpointRecoveryTests
{
    private static readonly TimeSpan HalfSecond = TimeSpan.FromMilliseconds(500);

    [Fact]
    public async Task EveryDeviceOpensWithTheConfiguredBuffers()
    {
        await using var bench = new EngineBench();

        await bench.StartAsync();

        Assert.Equal(3, bench.System.Streams.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(40), bench.System.Render(CableInput).Buffer);
        Assert.Equal(TimeSpan.FromMilliseconds(100), bench.System.Capture(Microphone).Buffer);
        var status = bench.Engine.GetEndpointStatus(EndpointRole.Me);
        Assert.Equal(EndpointState.Running, status.State);
        Assert.Equal("Headphones (USB Audio)", status.DeviceName);
        Assert.Equal(48000, status.DeviceSampleRate);
        Assert.Null(status.NextRetryAt);
    }

    [Fact]
    public async Task ALostOutputClosesAloneAndIsNoGlitch()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, voice: 0.1f);
        bench.HeadphonesDevice.IsActive = false;

        bench.System.Render(Headphones).Lose();
        await bench.SettleAsync();
        var heard = bench.Run(100, voice: 0.1f);

        Assert.True(bench.System.Render(Headphones).IsDisposed);
        Assert.True(bench.System.Render(CableInput).IsRunning);
        Assert.True(bench.System.Capture(Microphone).IsRunning);
        Assert.All(heard, sample => Assert.Equal(0.1f, sample, 3));
        Assert.Single(bench.Statuses, status => status.Problem == EndpointProblem.Lost);
        var statistics = bench.Engine.GetStatistics();
        Assert.Equal(0, statistics.GlitchCount);
        Assert.Equal(1, statistics.Me.Endpoint.Losses);
        Assert.Equal(0, statistics.Others.Endpoint.Losses);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Others));
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AReturningDeviceIsReopenedWithItsLevelsAndWithoutTouchingTheOther()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Engine.SetChannelLevel(EngineChannel.Sounds, 0.5f);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        var voice = bench.Engine.PlaySound(TestAudio.ConstantClip(480_000, 0.4f)).Voice;
        bench.Run(20);

        bench.HeadphonesDevice.IsActive = false;
        bench.System.RaiseChanged(Headphones);
        bench.System.Render(Headphones).Lose();
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(EndpointState.Waiting, bench.StateOf(EndpointRole.Me));
        Assert.Equal(EndpointProblem.NotPresent, bench.ProblemOf(EndpointRole.Me));

        bench.HeadphonesDevice.IsActive = true;
        bench.System.RaiseChanged(Headphones);
        await bench.AdvanceAsync(HalfSecond);

        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
        Assert.Equal(2, bench.System.StreamsOf(Headphones).Count);
        Assert.Single(bench.System.StreamsOf(CableInput));
        Assert.Equal(0.2f, bench.Run(5)[^1], 3);

        // The sound went on for others only; a new one plays on both again, at the same level.
        var voices = new VoiceInfo[4];
        Assert.Equal(1, bench.Engine.GetVoices(voices));
        Assert.Equal((voice, AudioOutputs.Others), (voices[0].Voice, voices[0].PlayingOn));
        Assert.Equal(AudioOutputs.Both, bench.Engine.PlaySound(TestAudio.ConstantClip(4800, 0.4f)).PlayingOn);
        bench.Run(1);
        Assert.Equal(0.2f, bench.System.Render(Headphones).Pump()[^1], 3);
    }

    [Fact]
    public async Task AStreamThatEndsWhileItsDeviceStaysIsReopenedAlmostAtOnce()
    {
        // This is what a changed format or a short exclusive use looks like.
        await using var bench = new EngineBench();
        await bench.StartAsync();
        await bench.AdvanceAsync(TimeSpan.FromSeconds(10));
        bench.CableDevice.SampleRate = 44100;

        bench.System.Render(CableInput).Lose();
        await bench.AdvanceAsync(HalfSecond);

        var status = bench.Engine.GetEndpointStatus(EndpointRole.Others);
        Assert.Equal(EndpointState.Running, status.State);
        Assert.Equal(44100, status.DeviceSampleRate);
        Assert.Equal(2, bench.Engine.GetStatistics().Others.Endpoint.Opens);
    }

    [Fact]
    public async Task ADeviceThatReturnsUnderAnotherIdIsNotUsed()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.System.Remove(Headphones);
        bench.System.Render(Headphones).Lose();
        bench.System.Add(new FakeEndpoint("headphones-2", "Headphones (USB Audio)", "USB Audio", AudioDeviceDirection.Render));
        bench.System.RaiseChanged("headphones-2");

        await bench.AdvanceAsync(TimeSpan.FromSeconds(5));

        var status = bench.Engine.GetEndpointStatus(EndpointRole.Me);
        Assert.Equal(EndpointState.Waiting, status.State);
        Assert.Equal(EndpointProblem.NotFound, status.Problem);
        Assert.Equal("Old headphones name", status.DeviceName);
        Assert.Empty(bench.System.StreamsOf("headphones-2"));
    }

    [Fact]
    public async Task AFlappingDeviceIsOpenedOnceAtATimeAndEveryStreamIsClosed()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();

        for (var cycle = 0; cycle < 20; cycle++)
        {
            bench.HeadphonesDevice.IsActive = cycle % 2 == 1;
            if (bench.System.Render(Headphones).IsRunning)
            {
                bench.System.Render(Headphones).Lose();
            }

            bench.System.RaiseChanged(Headphones);
            await bench.AdvanceAsync(TimeSpan.FromMilliseconds(100));
        }

        await bench.AdvanceAsync(TimeSpan.FromSeconds(3));

        var streams = bench.System.StreamsOf(Headphones);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
        Assert.Equal(1, streams.Count(stream => !stream.IsDisposed));
        Assert.Equal(1, bench.HeadphonesDevice.MostOpenAtOnce);

        // The burst of changes was waited out; the device was not opened at each of its 10 returns.
        Assert.InRange(streams.Count, 2, 5);
    }

    [Fact]
    public async Task ALostMicrophoneIsSilentAndNothingOldIsHeardWhenItReturns()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, voice: 0.5f);
        Assert.Equal(0.5f, bench.Tick(0.5f)[^1], 3);

        bench.MicrophoneDevice.IsActive = false;
        bench.System.Capture(Microphone).Lose();
        await bench.SettleAsync();
        bench.Run(2);
        Assert.Equal(0f, TestAudio.Peak(bench.Run(50)));
        Assert.True(bench.System.Render(CableInput).IsRunning);

        bench.MicrophoneDevice.IsActive = true;
        bench.System.RaiseChanged(Microphone);
        await bench.AdvanceAsync(HalfSecond);
        var heard = bench.Run(50, voice: 0.1f);

        Assert.InRange(TestAudio.Peak(heard), 0.099f, 0.101f);
        Assert.Equal(0.1f, heard[^1], 3);
        Assert.Equal(0, bench.Engine.GlitchCount);
        Assert.Equal(1, bench.Engine.GetStatistics().Microphone.Endpoint.Losses);
    }

    [Fact]
    public async Task ChangesToOtherDevicesDoNothing()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var before = bench.Statuses.Count;

        bench.System.RaiseChanged("some-other-device");
        bench.System.RaiseChanged(Headphones);
        await bench.AdvanceAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(3, bench.System.OpenCalls);
        Assert.Equal(before, bench.Statuses.Count);
    }

    [Fact]
    public async Task AnAudioServiceRestartIsWaitedOutAndEverythingReopens()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.System.ServiceError = new FakeAudioException(EndpointErrors.ServiceNotRunning);
        foreach (var stream in bench.System.Streams)
        {
            stream.Lose();
        }

        await bench.AdvanceAsync(TimeSpan.FromSeconds(4));
        Assert.All(Enum.GetValues<EndpointRole>(), role => Assert.Equal(EndpointProblem.AudioServiceUnavailable, bench.ProblemOf(role)));

        // Windows cannot report the return: its notifications died with the service. Only the retries help.
        bench.System.ServiceError = null;
        await bench.AdvanceAsync(TimeSpan.FromSeconds(10));

        Assert.All(Enum.GetValues<EndpointRole>(), role => Assert.Equal(EndpointState.Running, bench.StateOf(role)));
        Assert.Equal(6, bench.System.Streams.Count);
    }

    [Fact]
    public async Task ADeviceInUseIsTriedAtGrowingIntervals()
    {
        await using var bench = new EngineBench();
        bench.CableDevice.OpenError = new FakeAudioException(EndpointErrors.DeviceInUse);
        await bench.StartAsync(Configuration with { Me = EndpointSelection.None, Microphone = EndpointSelection.None });
        Assert.Equal(EndpointProblem.InUseExclusive, bench.ProblemOf(EndpointRole.Others));
        Assert.Equal(EndpointErrors.DeviceInUse, bench.Engine.GetEndpointStatus(EndpointRole.Others).HResult);

        List<double> seconds = [];
        var calls = bench.System.OpenCalls;
        var elapsed = TimeSpan.Zero;
        var last = elapsed;
        while (seconds.Count < 7)
        {
            await bench.AdvanceAsync(TimeSpan.FromMilliseconds(100));
            elapsed += TimeSpan.FromMilliseconds(100);
            if (bench.System.OpenCalls > calls)
            {
                calls++;
                seconds.Add((elapsed - last).TotalSeconds);
                last = elapsed;
            }
        }

        Assert.Equal([0.5, 1, 2, 5, 10, 30, 30], seconds);
        Assert.Equal(calls, bench.System.OpenCalls);

        // A change from Windows, or the user, starts again from the shortest interval.
        bench.CableDevice.OpenError = null;
        bench.Engine.RetryEndpoint(EndpointRole.Others);
        await bench.SettleAsync();
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Others));
    }

    [Fact]
    public async Task AMicrophoneWithoutPermissionSaysSo()
    {
        await using var bench = new EngineBench();
        bench.MicrophoneDevice.OpenError = new UnauthorizedAccessException();

        await bench.StartAsync();

        Assert.Equal(EndpointState.Failed, bench.StateOf(EndpointRole.Microphone));
        Assert.Equal(EndpointProblem.AccessDenied, bench.ProblemOf(EndpointRole.Microphone));
        Assert.Equal(1, bench.Engine.GetStatistics().Microphone.Endpoint.OpenFailures);
    }

    [Fact]
    public async Task AnEngineStartedWithoutTheHeadphonesUsesTheRestAndOpensThemWhenTheyAppear()
    {
        await using var bench = new EngineBench();
        bench.HeadphonesDevice.IsActive = false;

        await bench.StartAsync();

        Assert.True(bench.Engine.IsRunning);
        Assert.Equal(EndpointState.Waiting, bench.StateOf(EndpointRole.Me));
        Assert.Equal(AudioOutputs.Others, bench.Engine.PlaySound(TestAudio.ConstantClip(4800, 0.1f)).PlayingOn);
        Assert.Equal(
            PlayRefusal.NoOutput,
            bench.Engine.PlaySound(TestAudio.ConstantClip(4800, 0.1f), new PlayOptions { OthersSend = 0f }).Refusal);

        bench.HeadphonesDevice.IsActive = true;
        bench.System.RaiseChanged(Headphones);
        await bench.AdvanceAsync(HalfSecond);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
    }

    [Fact]
    public async Task AnAbsentDeviceIsLookedForEveryMinuteWithoutRepeatedEvents()
    {
        await using var bench = new EngineBench();
        bench.HeadphonesDevice.IsActive = false;
        await bench.StartAsync();
        await bench.AdvanceAsync(TimeSpan.FromSeconds(130));
        Assert.Single(bench.Statuses, status => status.Role == EndpointRole.Me);

        bench.HeadphonesDevice.IsActive = true;
        await bench.AdvanceAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
    }

    [Fact]
    public async Task ARecordingDeviceCannotBeAnOutput()
    {
        await using var bench = new EngineBench();

        await bench.StartAsync(Configuration with { Me = EndpointSelection.Device(Microphone) });

        Assert.Equal(EndpointState.Blocked, bench.StateOf(EndpointRole.Me));
        Assert.Equal(EndpointProblem.WrongDirection, bench.ProblemOf(EndpointRole.Me));
    }

    [Fact]
    public async Task ADeviceThatHangsWhileOpeningHoldsUpNeitherTheOthersNorAStop()
    {
        await using var bench = new EngineBench();
        bench.HeadphonesDevice.OpenGate.Hang();
        var start = bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken);
        await WaitUntilAsync(
            () => bench.StateOf(EndpointRole.Others) == EndpointState.Running && bench.StateOf(EndpointRole.Microphone) == EndpointState.Running,
            "The other devices waited for the one that hangs.");

        // On a busy PC the others may be done before its turn comes. Its time limit runs only once the call does.
        await WaitUntilAsync(() => bench.HeadphonesDevice.OpenGate.IsBlocking, "The device that hangs was not opened.");

        // Others can be heard while the headphones still hang.
        Assert.Equal(EndpointState.Opening, bench.StateOf(EndpointRole.Me));
        Assert.False(start.IsCompleted);
        Assert.Equal(AudioOutputs.Others, bench.Engine.PlaySound(TestAudio.ConstantClip(48000, 0.2f)).PlayingOn);
        Assert.Equal(0.2f, bench.Run(5)[^1], 3);

        bench.Time.Advance(EndpointController.CallLimit);
        await start;
        Assert.Equal(EndpointState.Failed, bench.StateOf(EndpointRole.Me));
        Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Me));

        // It is not tried again by itself: every try could leave another thread stuck.
        await bench.AdvanceAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, bench.System.OpenCalls);

        // A late success is closed again and never used.
        bench.HeadphonesDevice.OpenGate.Release();
        await WaitUntilAsync(() => bench.System.StreamsOf(Headphones) is [{ IsDisposed: true }], "The late stream was not closed.");
        Assert.Equal(EndpointState.Failed, bench.StateOf(EndpointRole.Me));

        bench.System.RaiseChanged(Headphones);
        await bench.AdvanceAsync(HalfSecond);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
    }

    [Fact]
    public async Task ADeviceWhosePropertiesHangFailsAlone()
    {
        await using var bench = new EngineBench();
        bench.HeadphonesDevice.DescribeGate.Hang();
        var start = bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => bench.StateOf(EndpointRole.Others) == EndpointState.Running, "The others output waited.");
        await WaitUntilAsync(() => bench.HeadphonesDevice.DescribeGate.IsBlocking, "The headphones were not looked at.");

        bench.Time.Advance(EndpointController.CallLimit);
        await start;

        Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Me));
        bench.HeadphonesDevice.DescribeGate.Release();
    }

    [Fact]
    public async Task ADeviceThatHangsWhileClosingIsAbandonedAndReplaced()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, voice: 0.5f);
        var stuck = bench.System.Capture(Microphone);
        bench.MicrophoneDevice.CloseGate.Hang();

        stuck.Lose();
        await WaitUntilAsync(() => bench.MicrophoneDevice.CloseGate.IsBlocking, "The microphone was not closed.");
        Assert.NotEmpty(bench.System.Render(CableInput).Pump());
        bench.Time.Advance(EndpointController.CallLimit);
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
        Assert.NotSame(stuck, bench.System.Capture(Microphone));

        // The abandoned capture thread comes back to life and delivers old speech beside the new one.
        bench.Run(3);
        var heard = 0f;
        for (var i = 0; i < 50; i++)
        {
            stuck.Push(TestAudio.Constant(Block, 0.9f), Realtime.AudioClock.Now(bench.Time));
            heard = Math.Max(heard, TestAudio.Peak(bench.Tick(0.1f)));
        }

        Assert.InRange(heard, 0.099f, 0.101f);
        Assert.Equal(0, bench.Engine.GetStatistics().Microphone.Overruns);

        // Its late end does not close the new stream.
        stuck.Lose();
        await bench.SettleAsync();
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
        bench.MicrophoneDevice.CloseGate.Release();
    }

    [Fact]
    public async Task AFaultInTheEnginesOwnCodeIsReportedAsThat()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();

        bench.System.Render(Headphones).Stop(new InvalidOperationException("A bug."));
        await bench.SettleAsync();

        Assert.Equal(EndpointState.Failed, bench.StateOf(EndpointRole.Me));
        Assert.Equal(EndpointProblem.Internal, bench.ProblemOf(EndpointRole.Me));
        Assert.Equal("A bug.", bench.Engine.GetEndpointStatus(EndpointRole.Me).Detail);
    }

    [Fact]
    public async Task OnlyWhatChangedIsReopened()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var cancellation = TestContext.Current.CancellationToken;
        bench.System.Add(new FakeEndpoint("speakers", "Speakers", "Speakers", AudioDeviceDirection.Render));

        var status = await bench.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.Device("speakers"), cancellation);

        Assert.Equal((EndpointState.Running, "speakers"), (status.State, status.DeviceId));
        Assert.Equal(1, bench.System.Render(Headphones).Drains);
        Assert.True(bench.System.Render(Headphones).IsDisposed);
        Assert.Equal(4, bench.System.OpenCalls);

        await bench.Engine.ConfigureAsync(Configuration with { Me = EndpointSelection.Device("speakers"), BufferDuration = TimeSpan.FromMilliseconds(20) }, cancellation);
        Assert.Equal(6, bench.System.OpenCalls);

        status = await bench.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.None, cancellation);
        Assert.Equal((EndpointState.Off, EndpointProblem.NotSelected), (status.State, status.Problem));
        Assert.Equal(0, bench.Engine.GetStatistics().Me.Endpoint.Losses);
    }

    [Fact]
    public async Task AChangeToOneDeviceDoesNotTryAnotherThatHangsAgain()
    {
        await using var bench = new EngineBench();
        var cancellation = TestContext.Current.CancellationToken;
        bench.HeadphonesDevice.OpenGate.Hang();
        try
        {
            var start = bench.Engine.StartAsync(Configuration, cancellation);
            await WaitUntilAsync(() => bench.HeadphonesDevice.OpenGate.IsBlocking, "Nothing was opened.");
            await WaitUntilAsync(
                () => bench.StateOf(EndpointRole.Others) == EndpointState.Running && bench.StateOf(EndpointRole.Microphone) == EndpointState.Running,
                "The other devices were not opened.");
            bench.Time.Advance(EndpointController.CallLimit);
            await start;

            // A new name to show is no reason either.
            await bench.Engine.ConfigureAsync(
                Configuration with { Others = EndpointSelection.None, Me = EndpointSelection.Device(Headphones, "New name") }, cancellation);
            bench.Engine.SetVoiceSource(VoiceSource.None);
            await bench.SettleAsync();

            Assert.Equal(3, bench.System.OpenCalls);
            Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Me));
            Assert.Equal(EndpointState.Off, bench.StateOf(EndpointRole.Others));
        }
        finally
        {
            bench.HeadphonesDevice.OpenGate.Release();
        }

        // Selecting the same device again is a request to try it.
        var status = await bench.Engine.SelectEndpointAsync(EndpointRole.Me, Configuration.Me, cancellation);
        Assert.Equal(EndpointState.Running, status.State);
    }

    [Fact]
    public async Task AConfigurationThatStillWaitsNeverTurnsTheMicrophoneOnAgain()
    {
        await using var bench = new EngineBench();
        var cancellation = TestContext.Current.CancellationToken;
        var off = Configuration with { VoiceSource = VoiceSource.None };
        await bench.StartAsync(off);

        // Other changes keep the engine busy, so that some configurations have to wait for their turn.
        using var stop = new CancellationTokenSource();
        var others = Enumerable.Range(0, 2).Select(_ => Task.Run(
            async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    await bench.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.None, cancellation);
                }
            },
            cancellation)).ToArray();

        for (var i = 0; i < 300; i++)
        {
            var on = bench.Engine.ConfigureAsync(Configuration, cancellation);
            bench.Engine.SetVoiceSource(VoiceSource.None);
            await on;
            Assert.Equal(VoiceSource.None, bench.Engine.GetStatistics().VoiceBus.Source);
        }

        await stop.CancelAsync();
        await Task.WhenAll(others);
        await bench.SettleAsync();
        Assert.Equal(EndpointState.Off, bench.StateOf(EndpointRole.Microphone));

        // A configuration made after it counts again.
        await bench.Engine.ConfigureAsync(Configuration, cancellation);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AMicrophoneThatIsNoLongerWantedWhenItOpensIsNeverUsed()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync(Configuration with { Microphone = EndpointSelection.None });
        var next = bench.System.Add(new FakeEndpoint("next", "Next", "Next", AudioDeviceDirection.Capture));
        bench.MicrophoneDevice.OpenGate.Hang();
        next.DescribeGate.Hang();
        try
        {
            var first = Select(bench, EndpointRole.Microphone, Microphone);
            await WaitUntilAsync(() => bench.MicrophoneDevice.OpenGate.IsBlocking, "The first one was not opened.");
            var second = Select(bench, EndpointRole.Microphone, "next");
            bench.MicrophoneDevice.OpenGate.Release();
            await first;
            await WaitUntilAsync(() => next.DescribeGate.IsBlocking, "The second one was not looked at.");

            Assert.True(bench.System.Capture(Microphone).IsDisposed);
            Assert.False(bench.System.Capture(Microphone).IsStarted);
            Assert.Equal(0f, TestAudio.Peak(bench.Run(50, voice: 0.5f)));

            next.DescribeGate.Release();
            Assert.Equal((EndpointState.Running, "next"), ((await second).State, (await second).DeviceId));
            await bench.SettleAsync();
            Assert.DoesNotContain(bench.Statuses, status => status is { State: EndpointState.Running, DeviceId: Microphone });
        }
        finally
        {
            bench.MicrophoneDevice.OpenGate.Release();
            next.DescribeGate.Release();
        }
    }

    [Fact]
    public async Task AMicrophoneTurnedOffWhileWindowsIsAskedAboutItIsNeverOpened()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync(Configuration with { Microphone = EndpointSelection.None });
        bench.MicrophoneDevice.DescribeGate.Hang();
        try
        {
            var on = Select(bench, EndpointRole.Microphone, Microphone);
            await WaitUntilAsync(() => bench.MicrophoneDevice.DescribeGate.IsBlocking, "It was not looked at.");
            var off = bench.Engine.SelectEndpointAsync(EndpointRole.Microphone, EndpointSelection.None, TestContext.Current.CancellationToken);
            bench.MicrophoneDevice.DescribeGate.Release();
            await on;
            await off;
            await bench.SettleAsync();
        }
        finally
        {
            bench.MicrophoneDevice.DescribeGate.Release();
        }

        Assert.Empty(bench.System.StreamsOf(Microphone));
        Assert.Equal(EndpointState.Off, bench.StateOf(EndpointRole.Microphone));
    }

    [Fact]
    public async Task AMicrophoneThatOpensAfterItWasGivenUpDoesNotStart()
    {
        await using var bench = new EngineBench();
        bench.MicrophoneDevice.OpenGate.Hang();
        try
        {
            var start = bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => bench.MicrophoneDevice.OpenGate.IsBlocking, "It was not opened.");
            bench.Time.Advance(EndpointController.CallLimit);
            await start;
            Assert.Equal(EndpointProblem.Unresponsive, bench.ProblemOf(EndpointRole.Microphone));
        }
        finally
        {
            bench.MicrophoneDevice.OpenGate.Release();
        }

        await WaitUntilAsync(() => bench.System.StreamsOf(Microphone) is [{ IsDisposed: true }], "The late microphone stayed open.");
        Assert.False(bench.System.Capture(Microphone).IsStarted);
    }

    [Theory]
    [InlineData(EndpointRole.Microphone, AudioDeviceDirection.Capture)]
    [InlineData(EndpointRole.Others, AudioDeviceDirection.Render)]
    public async Task ADeviceThatIsReplacedCarriesNoVoiceFromThatMomentOn(EndpointRole role, AudioDeviceDirection direction)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, voice: 0.5f);
        var next = bench.System.Add(new FakeEndpoint("next", "Next", "Next", direction));
        next.DescribeGate.Hang();
        try
        {
            // The old one stays open while Windows is slow to say what the new one is.
            var select = Select(bench, role, "next");
            await WaitUntilAsync(() => next.DescribeGate.IsBlocking, "The new device was not looked at.");
            Assert.All(bench.System.Streams, stream => Assert.True(stream.IsRunning));
            bench.Tick(0.5f);

            Assert.Equal(0f, TestAudio.Peak(bench.Run(50, voice: 0.5f)));

            next.DescribeGate.Release();
            Assert.Equal(EndpointState.Running, (await select).State);
        }
        finally
        {
            next.DescribeGate.Release();
        }
    }

    [Fact]
    public async Task CountersGoOnAcrossReopenedStreams()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        for (var round = 0; round < 3; round++)
        {
            bench.Run(20);

            // The device had played everything: an underrun. Asking for so much runs the voice queue dry too.
            bench.System.Render(Headphones).Pump(480 * 4);
            bench.Run(10);
            bench.System.Render(Headphones).Lose();
            await bench.AdvanceAsync(TimeSpan.FromSeconds(6));
        }

        var statistics = bench.Engine.GetStatistics();
        Assert.Equal(4, statistics.Me.Endpoint.Opens);
        Assert.Equal(3, statistics.Me.Endpoint.Losses);
        Assert.Equal(97, statistics.Me.Callbacks);
        Assert.Equal(3, statistics.Me.Underruns);
        Assert.Equal(3, statistics.Me.MicrophoneQueue.Underruns);

        // What was on its way to others when the clock was moved on is too old to be heard.
        Assert.Equal(2, statistics.Others.MicrophoneQueue.Resyncs);
        Assert.Equal(8, statistics.GlitchCount);
        Assert.InRange(statistics.Me.Endpoint.RunningTime, TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(20));

        bench.Engine.ResetStatistics();
        statistics = bench.Engine.GetStatistics();
        Assert.Equal((0, 0L, 0L), (statistics.GlitchCount, statistics.Me.Callbacks, statistics.Others.Callbacks));
        Assert.Equal((0L, TimeSpan.Zero), (statistics.Me.Endpoint.Opens, statistics.Me.Endpoint.RunningTime));
        bench.Run(5);
        Assert.Equal(5, bench.Engine.GetStatistics().Others.Callbacks);
        Assert.True(bench.Engine.GetStatistics().IsRunning);
    }

    private static Task<EndpointStatus> Select(EngineBench bench, EndpointRole role, string deviceId) =>
        bench.Engine.SelectEndpointAsync(role, EndpointSelection.Device(deviceId), TestContext.Current.CancellationToken);
}
