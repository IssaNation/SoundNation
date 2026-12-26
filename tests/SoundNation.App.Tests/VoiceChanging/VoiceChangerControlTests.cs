using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Core.Settings;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.Tests.VoiceChanging;

/// <summary>
/// The voice changer of the app with a stand-in for the engine. What counts most: while it is on, the real voice is never heard.
/// </summary>
/// <remarks>The audio engine is watched at every call and not only at the end, by <see cref="FakeAudioEngine.WasMicrophoneHeard"/>.</remarks>
public sealed class VoiceChangerControlTests
{
    private const string Engine = @"C:\Engines\one";
    private const string OtherEngine = @"C:\Engines\two";

    [AvaloniaFact]
    public async Task TheRealVoiceIsSilentFromTheMomentItIsTurnedOn()
    {
        var helper = new FakeVoiceHelper();
        helper.MayLoad.Reset();
        using var bench = await StartAsync(cage: new() { Helper = () => helper });
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);

        bench.Changer.SetOn(true);

        Assert.False(bench.App.Engine.IsMicrophoneHeard);
        Assert.Equal(VoiceSource.External, bench.App.Engine.Configuration!.VoiceSource);
        await bench.WaitForAsync(VoiceChangingState.Loading);
        Assert.Empty(bench.Cues);

        helper.MayLoad.Set();
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal([VoiceCue.Changed], bench.Cues);
        Assert.NotNull(bench.App.Engine.Transport);
        Assert.False(bench.App.Engine.IsMicrophoneHeard);
    }

    // Opening a device can hang for seconds.
    [AvaloniaFact]
    public async Task TheRealVoiceIsSilentAtOnceAlsoWhileTheAudioEngineIsBusy()
    {
        using var bench = await StartAsync();
        bench.App.Engine.HoldConfigure = new();
        bench.App.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Cable);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);

        bench.Changer.SetOn(true);

        Assert.False(bench.App.Engine.IsMicrophoneHeard);
        bench.App.Engine.WatchMicrophone();
        bench.App.Engine.HoldConfigure.SetResult();
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task ItCanBeTurnedOffAndOnWithoutStartingTheEngineAgain()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);

        bench.Changer.SetOn(false);

        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.True(bench.Changer.IsLoaded);
        Assert.True(bench.Changer.IsCoolingDown);

        bench.Changer.SetOn(true);

        Assert.Equal(VoiceChangingState.Ready, bench.Changer.State);
        Assert.False(bench.App.Engine.IsMicrophoneHeard);
        Assert.False(bench.Changer.IsCoolingDown);
        Assert.Single(bench.Cage.Helpers);
        Assert.Equal([VoiceCue.Changed, VoiceCue.Real, VoiceCue.Changed], bench.Cues);

        // After ten minutes.
        bench.Changer.SetOn(false);
        bench.Changer.EndCoolDown();
        Assert.False(bench.Changer.IsLoaded);
        await TestApp.WaitUntilAsync(() => bench.Cage.Helpers[0].Process.IsDisposed);
        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);

        bench.Changer.SetOn(true);
        Assert.False(bench.App.Engine.IsMicrophoneHeard);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal(2, bench.Cage.Helpers.Length);
    }

    [AvaloniaTheory]
    [InlineData("engine", VoiceChangingState.NoEngine, VoiceChangingProblem.None)]
    [InlineData("engine's files", VoiceChangingState.Failed, VoiceChangingProblem.EngineMissing)]
    [InlineData("voice", VoiceChangingState.Failed, VoiceChangingProblem.VoiceMissing)]
    [InlineData("graphics card", VoiceChangingState.Failed, VoiceChangingProblem.GraphicsCard)]
    [InlineData("good voice", VoiceChangingState.Failed, VoiceChangingProblem.Voice)]
    public async Task TheRealVoiceIsNotHeardEitherWhenItIsOnAndDoesNotWork(string missing, object state, object problem)
    {
        var cage = new FakeEngineCage();
        switch (missing)
        {
            case "engine's files":
                cage.StartFailure = new(VoiceChangingProblem.EngineMissing, "Gone.");
                break;
            case "graphics card":
                cage.Helper = () => new() { Start = """{"state":"failed","code":"graphics-card"}""" };
                break;
            case "good voice":
                cage.Helper = () => new() { Load = _ => """{"state":"refused","code":"voice"}""" };
                break;
        }

        using var bench = await StartAsync(isOn: true, cage: cage, change: changer => missing switch
        {
            "engine" => changer with { Engine = null },
            "voice" => changer with { Voice = "gone" },
            _ => changer,
        });

        await bench.WaitForAsync((VoiceChangingState)state);
        Assert.Equal((VoiceChangingProblem)problem, bench.Changer.Problem);
        Assert.True(bench.Changer.IsOn);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task ItIsNotTurnedOnWithoutAnEngineOrAVoice()
    {
        using var bench = await StartAsync(change: changer => changer with { Engine = null });
        Assert.False(bench.Changer.CanBeOn);

        bench.Changer.SetOn(true);

        Assert.False(bench.Changer.IsOn);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task AnEngineThatEndsStartsAgainAFewTimes()
    {
        using var bench = await StartAsync(isOn: true);
        for (var starts = 1; starts <= VoiceChangerControl.MaxRestarts; starts++)
        {
            await bench.WaitForAsync(VoiceChangingState.Ready);
            Assert.Equal(starts, bench.Cage.Helpers.Length);
            bench.Cage.Helpers[^1].Process.Kill();
            await TestApp.WaitUntilAsync(() => bench.Cage.Helpers.Length == starts + 1);
        }

        await bench.WaitForAsync(VoiceChangingState.Ready);
        bench.Cage.Helpers[^1].Process.Kill();
        await bench.WaitForAsync(VoiceChangingState.Failed);
        Assert.Equal(VoiceChangingProblem.Engine, bench.Changer.Problem);
        Assert.Equal(VoiceChangerControl.MaxRestarts + 1, bench.Cage.Helpers.Length);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
        Assert.Equal(Enumerable.Repeat(new[] { VoiceCue.Changed, VoiceCue.Lost }, VoiceChangerControl.MaxRestarts + 1).SelectMany(cues => cues), bench.Cues);

        // The user can still try it.
        bench.Changer.Retry();
        await bench.WaitForAsync(VoiceChangingState.Ready);
    }

    [AvaloniaFact]
    public async Task AnEngineThatDoesNotStartIsTriedAgainOnlyWhenTheUserWantsIt()
    {
        var cage = new FakeEngineCage { StartFailure = new(VoiceChangingProblem.EngineNotAllowed, "No.") };
        using var bench = await StartAsync(isOn: true, cage: cage);
        await bench.WaitForAsync(VoiceChangingState.Failed);
        Assert.Equal(VoiceChangingProblem.EngineNotAllowed, bench.Changer.Problem);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(cage.Calls);

        cage.StartFailure = null;
        bench.Changer.Retry();

        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal(VoiceChangingProblem.None, bench.Changer.Problem);
    }

    [AvaloniaFact]
    public async Task TurningItOffAndOnIsAnotherTry()
    {
        var cage = new FakeEngineCage { StartFailure = new(VoiceChangingProblem.Engine, "No.") };
        using var bench = await StartAsync(isOn: true, cage: cage);
        await bench.WaitForAsync(VoiceChangingState.Failed);

        bench.Changer.SetOn(false);
        cage.StartFailure = null;
        bench.Changer.SetOn(true);

        await bench.WaitForAsync(VoiceChangingState.Ready);
    }

    [AvaloniaFact]
    public async Task AnEngineThatEndsWhileItIsOffIsLeftAlone()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        bench.Changer.SetOn(false);

        bench.Cage.Helpers[0].Process.Kill();

        await TestApp.WaitUntilAsync(() => !bench.Changer.IsLoaded);
        Assert.Single(bench.Cage.Helpers);
        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);
        Assert.Equal([VoiceCue.Changed, VoiceCue.Real], bench.Cues);
    }

    [AvaloniaFact]
    public async Task WithoutAMicrophoneNothingIsLoaded()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);

        bench.App.Services.Audio.SetMicrophoneOn(false);

        Assert.False(bench.Changer.IsLoaded);
        Assert.Null(bench.App.Engine.Transport);

        bench.App.Services.Audio.SetMicrophoneOn(true);

        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task ItCanBeKeptReadyWhileTheRealVoiceIsHeard()
    {
        using var bench = await StartAsync();
        Assert.False(bench.Changer.IsLoaded);

        bench.Changer.SetKeepsReady(true);

        await TestApp.WaitUntilAsync(() => bench.Cage.Helpers is [{ Voices.Length: 1 }]);
        Assert.False(bench.Changer.IsCoolingDown);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.Empty(bench.Cues);

        bench.Changer.SetKeepsReady(false);

        Assert.True(bench.Changer.IsCoolingDown);
    }

    [AvaloniaFact]
    public async Task RemovingTheEngineMutesTheMicrophoneAndClosesTheFolderAfterTheProcess()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);

        await bench.Changer.RemoveEngineAsync();

        Assert.Equal(VoiceChangingState.NoEngine, bench.Changer.State);
        Assert.False(bench.Changer.IsOn);
        Assert.True(bench.App.Services.Audio.Microphone.Muted);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
        Assert.Equal([$"start {Engine}", $"close {Engine}", "delete"], bench.Cage.Calls);
    }

    [AvaloniaFact]
    public async Task RemovingTheEngineWhileItIsOffMutesNothing()
    {
        using var bench = await StartAsync();

        await bench.Changer.RemoveEngineAsync();

        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.Equal([$"close {Engine}", "delete"], bench.Cage.Calls);
    }

    [AvaloniaFact]
    public async Task AnotherEngineIsOpenedFirstAndTheOldOneClosedLast()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        bench.Cage.MayOpen.Reset();

        var use = bench.Changer.UseEngineAsync(OtherEngine);

        Assert.Equal(VoiceChangingState.PreparingEngine, bench.Changer.State);
        Assert.False(await bench.Changer.UseEngineAsync(OtherEngine));
        bench.Cage.MayOpen.Set();
        Assert.True(await use);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal(OtherEngine, bench.Changer.EngineFolder);
        var calls = bench.Cage.Calls;
        Assert.Equal($"open {OtherEngine} while a process runs", calls[1]);
        Assert.Contains($"start {OtherEngine}", calls);
        Assert.Contains(calls, call => call.StartsWith($"close {Engine}", StringComparison.Ordinal));
        Assert.DoesNotContain("delete", calls);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task AnEngineThatCannotBeOpenedChangesNothing()
    {
        using var bench = await StartAsync(cage: new() { OpenFailure = new(VoiceChangingProblem.EngineNotAllowed, "No.") });

        Assert.False(await bench.Changer.UseEngineAsync(OtherEngine));

        Assert.Equal(Engine, bench.Changer.EngineFolder);
        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);
        Assert.Empty(bench.Cage.Calls);
    }

    [AvaloniaFact]
    public async Task RemovingTheVoiceInUseMutesTheMicrophone()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        var folder = Path.GetDirectoryName(bench.Changer.Voice!.Model);

        Assert.True(await bench.Changer.RemoveAsync(bench.Changer.Voice!.Id));

        Assert.False(Directory.Exists(folder));
        Assert.Null(bench.Changer.Voice);
        Assert.False(bench.Changer.IsOn);
        Assert.Equal(VoiceChangingState.NoVoice, bench.Changer.State);
        Assert.True(bench.App.Services.Audio.Microphone.Muted);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task AVoiceThatCannotBeDeletedKeepsHowItIsUsed()
    {
        using var bench = await StartAsync();
        var voice = bench.Changer.Voice!;
        bench.Changer.Tune(bench.Changer.Tuning with { Pitch = 7 });
        await using (new FileStream(voice.Model, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(await bench.Changer.RemoveAsync(voice.Id));
        }

        Assert.Contains(bench.Changer.Voices, other => other.Id == voice.Id);
        bench.Changer.Choose(voice.Id);
        Assert.Equal(7, bench.Changer.Tuning.Pitch);

        Assert.True(await bench.Changer.RemoveAsync(voice.Id));
        Assert.Empty(bench.App.Settings.Current.Audio.Changer.Tunings);
    }

    [AvaloniaFact]
    public async Task RemovingAnotherVoiceChangesNothing()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        var used = bench.Changer.Voice!.Id;

        Assert.True(await bench.Changer.RemoveAsync(bench.Changer.Voices.Single(voice => voice.Id != used).Id));

        Assert.Equal(used, Assert.Single(bench.Changer.Voices).Id);
        Assert.Equal(VoiceChangingState.Ready, bench.Changer.State);
        Assert.False(bench.App.Services.Audio.Microphone.Muted);
        Assert.Single(bench.Cage.Helpers);
    }

    [AvaloniaFact]
    public async Task HowAVoiceIsUsedBelongsToThatVoice()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        var (first, second) = (bench.Changer.Voices[0], bench.Changer.Voices[1]);
        Assert.Equal(first.Id, bench.Changer.Voice!.Id);

        bench.Changer.Tune(bench.Changer.Tuning with { Pitch = 7 });
        await TestApp.WaitUntilAsync(() => bench.Cage.Helpers[0].Settings is [.., { Pitch: 7 }]);
        Assert.Equal(VoiceChangingState.Ready, bench.Changer.State);

        // Without waiting for the slider to be saved.
        bench.Changer.Choose(second.Id);
        Assert.Equal(second.Tuning, bench.Changer.Tuning);
        await TestApp.WaitUntilAsync(() => bench.Cage.Helpers[0].Voices.Length == 2);

        bench.Changer.Choose(first.Id);
        Assert.Equal(7, bench.Changer.Tuning.Pitch);
        Assert.Equal(7, bench.App.Settings.Current.Audio.Changer.Tunings[first.Id].Pitch);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal([VoiceCue.Changed], bench.Cues);
    }

    // A profile brings another voice at any moment.
    [AvaloniaFact]
    public async Task ASliderThatWasMovedCountsForTheVoiceOfThatMoment()
    {
        using var bench = await StartAsync();
        var (first, second) = (bench.Changer.Voices[0], bench.Changer.Voices[1]);
        bench.Changer.Tune(bench.Changer.Tuning with { Pitch = 7 });
        bench.App.Settings.Save(settings => settings with { Audio = settings.Audio with { Changer = settings.Audio.Changer with { Voice = second.Id } } });
        bench.Changer.Tune(bench.Changer.Tuning with { Pitch = -7 });

        bench.App.Quit();

        var tunings = bench.App.Store.Stored.Audio.Changer.Tunings;
        Assert.Equal((7, -7), (tunings[first.Id].Pitch, tunings[second.Id].Pitch));
    }

    // The bus of the audio engine notices it, also while the engine of the voice changer means to be ready.
    [AvaloniaFact]
    public async Task ThatPartsOfTheVoiceAreMissingIsToldForAWhile()
    {
        var helper = new FakeVoiceHelper();
        helper.MayLoad.Reset();
        using var bench = await StartAsync(isOn: true, cage: new() { Helper = () => helper });
        await bench.WaitForAsync(VoiceChangingState.Loading);

        // Nothing can come yet.
        bench.App.Engine.Raise(EngineEventKind.VoiceBusNotResponding);
        Dispatcher.UIThread.RunJobs();
        helper.MayLoad.Set();
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.False(bench.Changer.HasGaps);

        var changes = 0;
        bench.Changer.Changed += (_, _) => changes++;
        await Task.Run(() => bench.App.Engine.Raise(EngineEventKind.VoiceBusStalled));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((true, 1), (bench.Changer.HasGaps, changes));
        Assert.Equal(VoiceChangingState.Ready, bench.Changer.State);

        bench.App.Engine.VoiceBusState = VoiceBusState.ExternalStalled;
        bench.Changer.EndGaps();
        Assert.True(bench.Changer.HasGaps);
        bench.App.Engine.VoiceBusState = VoiceBusState.ExternalRunning;
        bench.Changer.EndGaps();
        Assert.Equal((false, 2), (bench.Changer.HasGaps, changes));

        bench.App.Engine.Raise(EngineEventKind.VoiceBusStalled);
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.Changer.HasGaps);
        bench.Changer.SetOn(false);
        Assert.False(bench.Changer.HasGaps);
        bench.Changer.SetOn(true);
        Assert.False(bench.Changer.HasGaps);
        Assert.Equal([VoiceCue.Changed, VoiceCue.Real, VoiceCue.Changed], bench.Cues);
    }

    // They pressed the hotkey twice in a game, and nobody heard them in between.
    [AvaloniaFact]
    public async Task WhoTurnsItOffBeforeItWasReadyHearsThatTheRealVoiceIsBack()
    {
        var helper = new FakeVoiceHelper();
        helper.MayLoad.Reset();
        using var bench = await StartAsync(cage: new() { Helper = () => helper });

        bench.Changer.SetOn(true);
        await bench.WaitForAsync(VoiceChangingState.Loading);
        Assert.Empty(bench.Cues);
        bench.Changer.SetOn(false);

        Assert.Equal([VoiceCue.Real], bench.Cues);
        helper.MayLoad.Set();
    }

    [AvaloniaFact]
    public async Task AVoiceThatIsAddedToNoneIsChosen()
    {
        using var bench = await StartAsync(change: changer => changer with { Voice = null });
        Assert.Equal(VoiceChangingState.NoVoice, bench.Changer.State);
        var source = bench.Changer.Voices[0];
        var progress = new List<double>();

        var added = await bench.Changer.AddAsync(
            [new("Third", source.Model, null, VoiceTuning.Default) { Bytes = source.Bytes }, new("Gone", source.Model + "x", null, VoiceTuning.Default) { Bytes = source.Bytes }],
            new Synchronous(progress),
            CancellationToken.None);

        Assert.Equal(1, added);
        Assert.Equal("Third", bench.Changer.Voice!.Name);
        Assert.Equal(3, bench.Changer.Voices.Length);
        Assert.Equal(VoiceChangingState.Off, bench.Changer.State);
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(0.5, progress[^1], 3);

        Assert.True(bench.Changer.Rename(bench.Changer.Voice.Id, "First"));
        Assert.Equal("First (2)", bench.Changer.Voice.Name);
    }

    [AvaloniaFact]
    public async Task AShorterDelayStartsTheEngineAgain()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        var before = bench.App.Engine.Transport!.Delay;

        bench.Changer.SetShortDelay(true);

        Assert.True(bench.App.Engine.Transport!.Delay < before);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        Assert.Equal(2, bench.Cage.Helpers.Length);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task TheLogHasNoPathsOfTheUser()
    {
        var cage = new FakeEngineCage { StartFailure = new(VoiceChangingProblem.Engine, $@"In {Engine}\infer and c:/engines/one/tools.") };
        using var bench = await StartAsync(isOn: true, cage: cage);
        await bench.WaitForAsync(VoiceChangingState.Failed);

        var line = Assert.Single(bench.App.LogLines, line => line.Contains("infer", StringComparison.Ordinal));
        Assert.DoesNotContain("one", line, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task QuittingEndsTheProcessAndSavesTheSlider()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        bench.Changer.Tune(bench.Changer.Tuning with { Pitch = -5 });

        bench.App.Quit();

        Assert.True(bench.Cage.Helpers[0].Process.IsDisposed);
        Assert.Equal(-5, bench.App.Store.Stored.Audio.Changer.Tunings.Single().Value.Pitch);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
    }

    // The window's thread is blocked while the app quits, and the folder would stay open to the engine for ever.
    [AvaloniaFact]
    public async Task QuittingWaitsUntilTheFolderOfARemovedEngineIsClosed()
    {
        using var bench = await StartAsync(isOn: true);
        await bench.WaitForAsync(VoiceChangingState.Ready);
        bench.Cage.MayClose.Reset();
        var removing = bench.Changer.RemoveEngineAsync();
        Assert.False(removing.IsCompleted);
        _ = Task.Delay(50, TestContext.Current.CancellationToken).ContinueWith(_ => bench.Cage.MayClose.Set(), TaskScheduler.Default);

        bench.App.Quit();

        Assert.Equal([$"start {Engine}", $"close {Engine}", "delete"], bench.Cage.Calls);
        await removing;
    }

    [AvaloniaFact]
    public async Task AFolderThatWasOpenedForNothingIsClosedWhenTheAppQuits()
    {
        using var bench = await StartAsync();
        bench.Cage.MayOpen.Reset();
        var opening = bench.Changer.UseEngineAsync(OtherEngine);
        _ = Task.Delay(50, TestContext.Current.CancellationToken).ContinueWith(_ => bench.Cage.MayOpen.Set(), TaskScheduler.Default);

        bench.App.Quit();

        Assert.Equal([$"open {OtherEngine}", $"close {OtherEngine}"], bench.Cage.Calls);
        Assert.False(await opening);
        Assert.Equal(Engine, bench.App.Store.Stored.Audio.Changer.Engine);
    }

    // With two voices, of which the first is chosen.
    private static async Task<Bench> StartAsync(bool isOn = false, FakeEngineCage? cage = null, Func<VoiceChangerSettings, VoiceChangerSettings>? change = null)
    {
        using var files = new TemporaryDirectory();
        var model = Path.Combine(files.Path, "voice.pth");
        await File.WriteAllBytesAsync(model, new byte[1 << 20]);
        var folder = new TemporaryDirectory();
        var library = new VoiceLibrary(TestApp.PathsIn(folder.Path).VoicesDirectory, _ => { });
        var first = await library.AddAsync(new("First", model, null, VoiceTuning.Default), null, CancellationToken.None);
        _ = await library.AddAsync(new("Second", model, null, VoiceTuning.Default with { Pitch = 3 }), null, CancellationToken.None);

        var changer = new VoiceChangerSettings { On = isOn, Engine = Engine, Voice = first.Id };
        var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { Changer = change?.Invoke(changer) ?? changer } }, directory: folder.Path);
        var bench = new Bench(app, cage ?? new(), library, folder);
        app.Engine.WatchMicrophone();
        await app.StartAsync();
        await TestApp.WaitUntilAsync(() => bench.Changer.Voices.Length == 2);
        return bench;
    }

    private sealed class Synchronous(List<double> reports) : IProgress<double>
    {
        public void Report(double value) => reports.Add(value);
    }

    private sealed class Bench : IDisposable
    {
        private readonly TemporaryDirectory _folder;

        public Bench(TestApp app, FakeEngineCage cage, VoiceLibrary library, TemporaryDirectory folder)
        {
            _folder = folder;
            App = app;
            Cage = cage;
            Changer = new(app.Engine, app.Settings, app.Services.Audio, library, cage, app.Services.Log.Write);
            Changer.Cue += (_, cue) => Cues.Add(cue);
            app.Services.VoiceChanging = Changer;
        }

        public TestApp App { get; }

        public FakeEngineCage Cage { get; }

        public VoiceChangerControl Changer { get; }

        public List<VoiceCue> Cues { get; } = [];

        public Task WaitForAsync(VoiceChangingState state) => TestApp.WaitUntilAsync(() => Changer.State == state);

        public void Dispose()
        {
            App.Dispose();
            _folder.Dispose();
        }
    }
}
