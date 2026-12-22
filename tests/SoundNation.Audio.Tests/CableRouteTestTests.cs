using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Endpoints;
using SoundNation.Audio.Tests.Fakes;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The route test on fake devices: each result it can have, and that it never records from what may be a real microphone.
/// </summary>
public sealed class CableRouteTestTests
{
    private const string Cable = "VB-Audio Virtual Cable";
    private const string OtherEnd = EngineBench.CableOutput;

    [Fact]
    public async Task TheToneIsHeardAtTheOtherEndAndOnlyOthersGetIt()
    {
        await using var bench = await StartAsync();
        var meHeard = 0f;
        var recordedFrom = new HashSet<string>();
        var testing = Test(bench);

        var result = await FinishAsync(bench, testing, sent =>
        {
            meHeard = Math.Max(meHeard, bench.Engine.Meters.Me.Peak);
            recordedFrom.UnionWith(bench.System.Streams.OfType<FakeCaptureDevice>().Select(stream => stream.EndpointId));
            return sent;
        });

        Assert.Equal(new(CableRouteOutcome.Heard), result);
        Assert.Equal(0, meHeard);
        Assert.Equal([EngineBench.Microphone, OtherEnd], recordedFrom.Order(StringComparer.Ordinal).Reverse());
        AssertEnded(bench);
    }

    [Fact]
    public async Task TheToneIsQuiet()
    {
        await using var bench = await StartAsync();
        var peak = 0f;

        await FinishAsync(bench, Test(bench), sent =>
        {
            peak = Math.Max(peak, TestAudio.Peak(sent));
            return sent;
        });

        Assert.InRange(ToneGenerator.LinearToDbfs(peak), CableRouteTest.ToneDbfs - 1, CableRouteTest.ToneDbfs + 0.1);
    }

    [Fact]
    public async Task ALevelAboveFullDoesNotMakeTheToneLouder()
    {
        await using var bench = await StartAsync();
        bench.Engine.SetChannelLevel(EngineChannel.Sounds, 16);
        bench.Engine.SetSendLevel(EngineChannel.Sounds, AudioOutputs.Others, 16);
        bench.Run(50);
        var peak = 0f;

        var result = await FinishAsync(bench, Test(bench), sent =>
        {
            peak = Math.Max(peak, TestAudio.Peak(sent));
            return sent;
        });

        Assert.Equal(CableRouteOutcome.Heard, result.Outcome);
        Assert.InRange(ToneGenerator.LinearToDbfs(peak), CableRouteTest.ToneDbfs - 1, CableRouteTest.ToneDbfs + 0.1);
    }

    [Fact]
    public async Task ACableThatLosesTheToneIsSilent()
    {
        await using var bench = await StartAsync();

        var result = await FinishAsync(bench, Test(bench), sent => new float[sent.Length]);

        Assert.Equal(new(CableRouteOutcome.Silent), result);
        AssertEnded(bench);
    }

    [Fact]
    public async Task OtherSoundInTheCableIsNotTakenForTheToneNorDoesItHideIt()
    {
        await using var bench = await StartAsync();
        var phase = 0.0;

        var lost = await FinishAsync(bench, Test(bench), sent => Music(sent.Length, ref phase));
        var arrived = await FinishAsync(bench, Test(bench), sent => Add(sent, Music(sent.Length, ref phase)));

        Assert.Equal(CableRouteOutcome.Silent, lost.Outcome);
        Assert.Equal(CableRouteOutcome.Heard, arrived.Outcome);
    }

    [Fact]
    public async Task TheSameToneFromElsewhereDoesNotCount()
    {
        // Such as a second copy that tests the same cable.
        await using var bench = await StartAsync();
        var (first, second) = (0.0, 0.0);

        var result = await FinishAsync(bench, Test(bench), sent =>
        {
            var tone = new float[sent.Length];
            var other = new float[sent.Length];
            ToneGenerator.FillSine(tone, CableRouteTest.FirstToneHz, 0.016f, ref first);
            ToneGenerator.FillSine(other, CableRouteTest.SecondToneHz, 0.016f, ref second);
            return Add(tone, other);
        });

        Assert.Equal(CableRouteOutcome.Silent, result.Outcome);
    }

    [Theory]
    [InlineData("USB Headset")]
    [InlineData("VB-Audio VoiceMeeter VAIO")]
    [InlineData(null)]
    public async Task ADeviceThatIsNoPlainCableIsNotRecordedUnlessTheUserChoosesIt(string? deviceName)
    {
        // A headset: one name for both ends, exactly like a cable, and the other end is a real microphone.
        await using var bench = await StartAsync(deviceName);

        Assert.Equal(new(CableRouteOutcome.OtherEndNotFound), await FinishAsync(bench, Test(bench)));
        Assert.Empty(bench.System.StreamsOf(OtherEnd));
        Assert.Equal(0, bench.Engine.ActiveVoiceCount);

        var chosen = await FinishAsync(bench, Test(bench, bench.CableFarEnd));
        Assert.Equal(new(CableRouteOutcome.Heard), chosen);
        AssertEnded(bench);
    }

    [Fact]
    public async Task ACableWithTwoRecordingEndsIsNotRecordedByItself()
    {
        await using var bench = await StartAsync();
        bench.System.Add(new FakeEndpoint("second-output", "CABLE Output 2", Cable, AudioDeviceDirection.Capture));

        var result = await FinishAsync(bench, new CableRouteTest(bench.Engine, () => bench.System, bench.Time).RunAsync(
            Info(bench.CableDevice),
            [.. Devices(bench), Info(bench.System, "second-output")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(new(CableRouteOutcome.OtherEndNotFound), result);
        Assert.Empty(bench.System.StreamsOf(OtherEnd));
    }

    [Fact]
    public async Task ADeviceThatIsNoCableAnyMoreIsNotRecorded()
    {
        await using var bench = await StartAsync();
        var devices = Devices(bench);
        var others = Info(bench.CableDevice);

        // The lists said cable, but by now Windows says something else.
        bench.CableFarEnd.DeviceName = "USB Headset";
        var result = await FinishAsync(bench, new CableRouteTest(bench.Engine, () => bench.System, bench.Time).RunAsync(
            others, devices, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(new(CableRouteOutcome.OtherEndNotFound), result);
        Assert.Empty(bench.System.StreamsOf(OtherEnd));
    }

    [Theory]
    [InlineData(EndpointErrors.AccessDenied, EndpointProblem.AccessDenied)]
    [InlineData(EndpointErrors.DeviceInUse, EndpointProblem.InUseExclusive)]
    [InlineData(unchecked((int)0x80004005), EndpointProblem.OpenFailed)]
    public async Task AnEndThatDoesNotOpenIsToldApartFromSilence(int error, EndpointProblem problem)
    {
        await using var bench = await StartAsync();
        bench.CableFarEnd.OpenError = new FakeAudioException(error);

        var result = await FinishAsync(bench, Test(bench));

        Assert.Equal(new(CableRouteOutcome.CouldNotRecord, problem), result);
        Assert.Equal(0, bench.Engine.ActiveVoiceCount);
    }

    [Fact]
    public async Task ADriverThatHangsIsGivenUpAndClosedOnceItAnswers()
    {
        await using var bench = await StartAsync();
        bench.CableFarEnd.OpenGate.Hang();

        var result = await FinishAsync(bench, Test(bench));

        Assert.Equal(new(CableRouteOutcome.CouldNotRecord, EndpointProblem.Unresponsive), result);
        bench.CableFarEnd.OpenGate.Release();
        await EngineBench.WaitUntilAsync(() => bench.System.StreamsOf(OtherEnd) is [{ IsDisposed: true }], "The late device stayed open.");
        Assert.False(bench.System.StreamsOf(OtherEnd)[0].IsStarted);
    }

    [Fact]
    public async Task AnEndThatDeliversNothingAtAllSaysNothingAboutTheCable()
    {
        await using var bench = await StartAsync();

        var result = await FinishAsync(bench, Test(bench), _ => null);

        Assert.Equal(new(CableRouteOutcome.CouldNotRecord), result);
        AssertEnded(bench);
    }

    [Fact]
    public async Task WithoutTheDeviceForOthersNothingIsRecorded()
    {
        await using var bench = await StartAsync();
        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.None, TestContext.Current.CancellationToken);
        Assert.Equal(new(CableRouteOutcome.OthersNotRunning, EndpointProblem.NotSelected), await FinishAsync(bench, Test(bench)));

        bench.CableDevice.OpenError = new FakeAudioException(EndpointErrors.DeviceInUse);
        await bench.Engine.SelectEndpointAsync(
            EndpointRole.Others, EndpointSelection.Device(EngineBench.CableInput), TestContext.Current.CancellationToken);
        Assert.Equal(new(CableRouteOutcome.OthersNotRunning, EndpointProblem.InUseExclusive), await FinishAsync(bench, Test(bench)));

        Assert.Empty(bench.System.StreamsOf(OtherEnd));
    }

    [Fact]
    public async Task ItWaitsForADeviceForOthersThatIsStillOpening()
    {
        await using var bench = await StartAsync();
        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.None, TestContext.Current.CancellationToken);
        var testing = Test(bench);

        _ = bench.Engine.SelectEndpointAsync(
            EndpointRole.Others, EndpointSelection.Device(EngineBench.CableInput), TestContext.Current.CancellationToken);

        Assert.Equal(new(CableRouteOutcome.Heard), await FinishAsync(bench, testing));
    }

    [Fact]
    public async Task ALateReportThatOthersIsBeingOpenedIsNotAChange()
    {
        await using var bench = await StartAsync();
        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.None, TestContext.Current.CancellationToken);
        using var reports = new ManualResetEventSlim();
        bench.Engine.EndpointStatusChanged += (_, _) => reports.Wait(TimeSpan.FromSeconds(20));
        var testing = Test(bench);

        _ = bench.Engine.SelectEndpointAsync(
            EndpointRole.Others, EndpointSelection.Device(EngineBench.CableInput), TestContext.Current.CancellationToken);
        await RunUntilRecordingAsync(bench, testing);
        reports.Set();

        Assert.Equal(new(CableRouteOutcome.Heard), await FinishAsync(bench, testing));
    }

    [Theory]
    [InlineData(EngineBench.CableInput)]
    [InlineData(EngineBench.CableOutput)]
    public async Task AChangeToEitherEndStopsIt(string id)
    {
        await using var bench = await StartAsync();
        var testing = Test(bench);
        await RunUntilRecordingAsync(bench, testing);

        bench.System.RaiseChanged(id);

        Assert.Equal(CableRouteOutcome.DevicesChanged, (await FinishAsync(bench, testing)).Outcome);
        AssertEnded(bench);
    }

    [Fact]
    public async Task AnotherDeviceForOthersOrALostRecordingEndsIt()
    {
        await using var bench = await StartAsync();
        var testing = Test(bench);
        await RunUntilRecordingAsync(bench, testing);
        _ = bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.None, TestContext.Current.CancellationToken);
        Assert.Equal(CableRouteOutcome.DevicesChanged, (await FinishAsync(bench, testing)).Outcome);

        await bench.Engine.SelectEndpointAsync(
            EndpointRole.Others, EndpointSelection.Device(EngineBench.CableInput), TestContext.Current.CancellationToken);
        testing = Test(bench);
        await RunUntilRecordingAsync(bench, testing);
        bench.System.Capture(OtherEnd).Lose();
        Assert.Equal(CableRouteOutcome.DevicesChanged, (await FinishAsync(bench, testing)).Outcome);
        AssertEnded(bench);
    }

    [Fact]
    public async Task CancellingStopsTheToneAndClosesTheRecording()
    {
        await using var bench = await StartAsync();
        using var cancel = new CancellationTokenSource();
        var testing = Test(bench, cancel: cancel);
        await RunUntilRecordingAsync(bench, testing);
        while (bench.Engine.ActiveVoiceCount == 0)
        {
            await StepAsync(bench, null);
        }

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FinishAsync(bench, testing));
        AssertEnded(bench);
    }

    [Fact]
    public async Task CancellingWhileTheEndOpensDoesNotLeaveItOpen()
    {
        await using var bench = await StartAsync();
        using var cancel = new CancellationTokenSource();
        bench.CableFarEnd.OpenGate.Hang();
        var testing = Test(bench, cancel: cancel);
        await EngineBench.WaitUntilAsync(() => bench.CableFarEnd.OpenGate.IsBlocking, "It was never opened.");

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => testing);

        bench.CableFarEnd.OpenGate.Release();
        await EngineBench.WaitUntilAsync(() => bench.System.StreamsOf(OtherEnd) is [{ IsDisposed: true }], "The device stayed open.");
        Assert.False(bench.System.StreamsOf(OtherEnd)[0].IsStarted);
    }

    private static async Task<EngineBench> StartAsync(string? deviceName = Cable)
    {
        var bench = new EngineBench();
        bench.CableDevice.DeviceName = deviceName;
        bench.CableFarEnd.DeviceName = deviceName;
        await bench.StartAsync();
        return bench;
    }

    private static Task<CableRouteResult> Test(EngineBench bench, FakeEndpoint? chosenEnd = null, CancellationTokenSource? cancel = null) =>
        new CableRouteTest(bench.Engine, () => bench.System, bench.Time).RunAsync(
            Info(bench.CableDevice), Devices(bench), chosenEnd is null ? null : Info(chosenEnd), cancel?.Token ?? TestContext.Current.CancellationToken);

    private static AudioDeviceInfo Info(FakeEndpoint endpoint) => endpoint.Describe().Device;

    private static AudioDeviceInfo Info(FakeEndpointSystem system, string id) => system.Describe(id)!.Device;

    private static List<AudioDeviceInfo> Devices(EngineBench bench) =>
        [Info(bench.HeadphonesDevice), Info(bench.CableDevice), Info(bench.CableFarEnd), Info(bench.MicrophoneDevice)];

    // Lets time pass until the test has ended. The cable carries what others hear to its other end, as `carry` makes of it.
    private static async Task<CableRouteResult> FinishAsync(
        EngineBench bench, Task<CableRouteResult> testing, Func<float[], float[]?>? carry = null)
    {
        while (!testing.IsCompleted)
        {
            await StepAsync(bench, carry);
        }

        return await testing;
    }

    private static async Task RunUntilRecordingAsync(EngineBench bench, Task testing)
    {
        while (bench.System.StreamsOf(OtherEnd) is not [.., { IsRunning: true }])
        {
            Assert.False(testing.IsCompleted, "It ended before it recorded.");
            await StepAsync(bench, null);
        }
    }

    private static async Task StepAsync(EngineBench bench, Func<float[], float[]?>? carry)
    {
        for (var i = 0; i < 5; i++)
        {
            var sent = bench.Tick();
            var received = carry is null ? sent : carry(sent);
            if (received is { Length: > 0 } && bench.System.StreamsOf(OtherEnd) is [.., FakeCaptureDevice { IsRunning: true } end])
            {
                end.Push(received, captureTime: 0);
            }
        }

        // Real time for the test itself, which goes on by the bench's clock.
        await Task.Delay(1, TestContext.Current.CancellationToken);
    }

    private static void AssertEnded(EngineBench bench)
    {
        Assert.All(bench.System.StreamsOf(OtherEnd), stream => Assert.True(stream.IsDisposed));
        Span<VoiceInfo> voices = new VoiceInfo[48];
        foreach (var voice in voices[..bench.Engine.GetVoices(voices)])
        {
            Assert.Equal(VoicePlayState.Ending, voice.State);
        }
    }

    private static float[] Music(int length, ref double phase)
    {
        var samples = new float[length];
        ToneGenerator.FillSine(samples, 440, 0.03f, ref phase);
        return samples;
    }

    private static float[] Add(float[] first, float[] second) => [.. first.Zip(second, (left, right) => left + right)];
}
