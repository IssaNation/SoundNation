using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Services;
using SoundNation.App.Shell;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.Tests;

/// <summary>
/// "Only for me", without exceptions: while it is on, others are sent nothing, whatever happens; and when it ends without the user
/// asking for it, the microphone is muted and they are told. The end of it with "Mute everything" is in <see cref="MixerControlTests"/>.
/// </summary>
/// <remarks>The engine is watched at every call and not only at the end, by <see cref="FakeAudioEngine.WasMicrophoneHeard"/>.</remarks>
public sealed class OnlyForMeTests
{
    private const EngineChannel Mic = EngineChannel.Microphone;

    private static readonly AudioDeviceInfo Speakers =
        new("{0.0.0.00000000}.{speakers}", "Speakers", AudioDeviceDirection.Render, 48000, 2);

    private static readonly AudioDeviceInfo OtherMicrophone =
        new("{0.0.1.00000000}.{other}", "Other Microphone", AudioDeviceDirection.Capture, 48000, 1);

    [AvaloniaTheory]
    [InlineData(false, 0)]
    [InlineData(false, 0.4)]
    [InlineData(true, 0)]
    [InlineData(true, 0.4)]
    public async Task ItsSwitchBringsBackWhatWasBefore(bool isMuted, double ownLevel)
    {
        using var app = await StartAsync();
        app.Services.Audio.SetMuted(Mic, isMuted);
        app.Services.Audio.SetSend(Mic, AudioOutputs.Me, ownLevel);
        app.Services.Audio.SaveSliders();
        var (before, mix, saves) = (app.Settings.Current, app.Services.Audio.Microphone, app.Store.Saved.Count);

        Begin(app);

        // Not muted, although it was: hearing oneself is what it is for.
        Assert.Equal(ownLevel == 0 ? 1 : (float)ownLevel, app.Engine.Channels[Mic].Me);
        Assert.Equal(mix, app.Services.Audio.Microphone);

        app.Services.Audio.SetOnlyForMe(false);

        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.Equal(!isMuted, app.Engine.IsMicrophoneHeard);
        Assert.Equal((float)ownLevel, app.Engine.Channels[Mic].Me);
        Assert.Equal(mix, app.Services.Audio.Microphone);

        // Nothing of it was saved, so a crash in between leaves nothing.
        Assert.Same(before, app.Settings.Current);
        Assert.Equal(saves, app.Store.Saved.Count);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task AMutedMicrophoneIsNeverHeardByOthersOnTheWayInAndOut()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetMuted(Mic, true);
        app.Engine.WatchMicrophone();

        app.Services.Audio.SetOnlyForMe(true);
        app.Services.Audio.SetOnlyForMe(false);

        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.True(app.Engine.Channels[Mic].Muted);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMuteEndsItMutedEvenWhereItWouldUnmute(bool wasMuted)
    {
        using var app = await StartAsync();
        app.Services.Audio.SetMuted(Mic, wasMuted);
        app.Services.Hotkeys.Set(HotkeyAction.MuteMicrophone, HotkeySetting.For(Chord.Parse("F6")));
        Begin(app);

        app.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();

        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.True(app.Services.Audio.Microphone.Muted);
        Assert.False(app.Engine.WasMicrophoneHeard || app.Engine.IsMicrophoneHeardByUser);
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.NotEqual(Texts.OnlyForMe_Ended, app.Services.Notices.Text);

        app.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Engine.IsMicrophoneHeard);
        Assert.Equal(0, app.Engine.Channels[Mic].Me);

        // The first tone was that of a mute.
        app.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Services.Audio.Microphone.Muted);
        var tones = app.Engine.PlayedClips;
        Assert.Equal(3, tones.Count);
        Assert.Same(tones[2], tones[0]);
        Assert.NotSame(tones[2], tones[1]);
    }

    // A button that showed "not muted" after it was pressed would be worse than none.
    [AvaloniaFact]
    public async Task TheMuteButtonsShowThatItIsStillMuted()
    {
        using var app = await StartAsync();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
        var flyout = new FlyoutWindow(new(app.Services, _ => { }), TimeProvider.System);
        flyout.Toggle();
        Dispatcher.UIThread.RunJobs();
        var page = (MicrophonePageViewModel)((MainWindowViewModel)window.DataContext!).CurrentPage;
        var onPage = window.GetVisualDescendants().OfType<ToggleButton>().Single(button => button.Name == "MuteButton");
        foreach (var button in new[] { onPage, flyout.MuteMicrophoneButton })
        {
            app.Services.Audio.SetMuted(Mic, true);
            Assert.Equal(Texts.Microphone_Muted, page.MuteText);
            Begin(app);
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsChecked);
            Assert.Equal(Texts.OnlyForMe_Muted, page.MuteText);

            ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IToggleProvider>()!.Toggle();
            Dispatcher.UIThread.RunJobs();

            Assert.False(app.Services.Audio.IsOnlyForMe || app.Engine.WasMicrophoneHeard);
            Assert.Equal(Texts.Microphone_Muted, page.MuteText);
            Assert.True(onPage.IsChecked);
            Assert.True(flyout.MuteMicrophoneButton.IsChecked);

            ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IToggleProvider>()!.Toggle();
            Dispatcher.UIThread.RunJobs();
            Assert.True(app.Engine.IsMicrophoneHeard);
            Assert.False(onPage.IsChecked);
            Assert.False(flyout.MuteMicrophoneButton.IsChecked);
        }

        flyout.Close();
    }

    // Two saves would leave the microphone live after a crash between them.
    [AvaloniaFact]
    public async Task TheSaveThatEndsItAlsoMutes()
    {
        (string Name, Action<AudioControl> Ends)[] ends =
        [
            ("other microphone", audio => audio.SelectDevice(EndpointRole.Microphone, OtherMicrophone)),
            ("no microphone", audio => audio.SelectDevice(EndpointRole.Microphone, null)),
            ("other output", audio => audio.SelectDevice(EndpointRole.Me, OtherOutput)),
            ("output switched", audio => audio.SelectHearingWithoutMicrophone(OtherOutput)),
            ("off", audio => audio.SetMicrophoneOn(false)),
        ];
        foreach (var (name, end) in ends)
        {
            using var app = await StartAsync();
            Assert.False(app.Services.Audio.Microphone.Muted);
            Begin(app);
            var saves = app.Store.Saved.Count;

            end(app.Services.Audio);
            Dispatcher.UIThread.RunJobs();

            Assert.False(app.Services.Audio.IsOnlyForMe, name);
            Assert.True(app.Store.Saved.Count > saves, name);
            Assert.All(app.Store.Saved.Skip(saves), saved => Assert.True(saved.Audio.MicrophoneMix.Muted, name));
            Assert.False(app.Engine.WasMicrophoneHeard, name);
            Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);
        }
    }

    // The engine tells it on a thread of its own, and the device can be back by the time that anybody looks.
    [AvaloniaTheory]
    [InlineData(EndpointRole.Microphone, false)]
    [InlineData(EndpointRole.Microphone, true)]
    [InlineData(EndpointRole.Me, false)]
    [InlineData(EndpointRole.Me, true)]
    public async Task ADeviceThatIsBackAtOnceEndsItMutedToo(EndpointRole role, bool endsBeforeTheNews)
    {
        using var app = await StartAsync();
        Begin(app);
        var status = app.Engine.GetEndpointStatus(role);
        app.Engine.SetStatus(status with { Problem = EndpointProblem.NotPresent, State = EndpointState.Waiting });
        app.Engine.SetStatus(status);
        Assert.True(app.Services.Audio.IsOnlyForMe);

        if (endsBeforeTheNews)
        {
            app.Services.Audio.SetOnlyForMe(false);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.False(app.Engine.WasMicrophoneHeard || app.Engine.IsMicrophoneHeardByUser);
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);

        // The next time is not ended by it.
        Begin(app);
        Dispatcher.UIThread.RunJobs();
        AssertOnlyForMe(app);
    }

    [AvaloniaFact]
    public async Task TheMessageThatOneIsMutedGoesWithTheMute()
    {
        using var app = await StartAsync();
        Begin(app);
        SetStatus(app, EndpointRole.Me, EndpointProblem.NotPresent);
        Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);

        app.Services.Audio.SetLevel(Mic, 0.5);
        Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);
        app.Services.Audio.SetMuted(Mic, false);
        Assert.Null(app.Services.Notices.Text);

        app.Services.Notices.Show("Airhorn is ready now.");
        app.Services.Audio.SetLevel(Mic, 0.6);
        Assert.Equal("Airhorn is ready now.", app.Services.Notices.Text);
    }

    // As when the settings were changed meanwhile, or two buttons are pressed at once.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMuteThatWasSoAlreadyEndsItToo(bool isMuted)
    {
        using var app = await StartAsync();
        app.Services.Audio.SetMuted(Mic, isMuted);
        Begin(app);

        app.Services.Audio.SetMuted(Mic, isMuted);

        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.True(app.Services.Audio.Microphone.Muted && app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.False(app.Engine.WasMicrophoneHeard || app.Engine.IsMicrophoneHeardByUser);
    }

    [AvaloniaFact]
    public async Task TheOtherHotkeysLeaveItOn()
    {
        using var app = await StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        HotkeyAction[] actions = [.. Enum.GetValues<HotkeyAction>().Except([HotkeyAction.MuteMicrophone, HotkeyAction.MuteEverything, HotkeyAction.SwitchOutput])];
        for (var i = 0; i < actions.Length; i++)
        {
            app.Services.Hotkeys.Set(actions[i], HotkeySetting.For(Chord.Parse($"Ctrl+F{(i % 12) + 1}")));
            Begin(app);

            // Twice, because many of them go back and forth.
            app.Services.Playback.Play(sound);
            app.Hotkeys.Press($"Ctrl+F{(i % 12) + 1}");
            app.Hotkeys.Release($"Ctrl+F{(i % 12) + 1}");
            Dispatcher.UIThread.RunJobs();
            AssertOnlyForMe(app);
            app.Hotkeys.Press($"Ctrl+F{(i % 12) + 1}");
            Dispatcher.UIThread.RunJobs();
            AssertOnlyForMe(app);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASoundThatMutesTheMicrophoneLeavesItOnAndCountsAfterwards(bool endsFirst)
    {
        using var app = await StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.TryEdit(library => library.SetSoundPlay(sound, SoundPlaySettings.Default with { MuteMicrophone = true }));
        Begin(app);

        app.Services.Playback.Play(sound);
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Services.Audio.SilencedBySound);
        AssertOnlyForMe(app);

        if (endsFirst)
        {
            app.Services.Audio.SetOnlyForMe(false);
            Assert.False(app.Engine.WasMicrophoneHeard);
            app.Engine.StopAllSounds();
            Dispatcher.UIThread.RunJobs();
        }
        else
        {
            app.Engine.StopAllSounds();
            Dispatcher.UIThread.RunJobs();
            AssertOnlyForMe(app);
            app.Services.Audio.SetOnlyForMe(false);
        }

        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task SlidersMoveAndAreSavedWithoutOthersHearing()
    {
        using var app = await StartAsync();
        Begin(app);

        app.Services.Audio.SetSend(Mic, AudioOutputs.Others, 0.7);
        app.Services.Audio.SetLevel(Mic, 0.5);
        app.Services.Audio.SetSend(Mic, AudioOutputs.Me, 0.3);
        app.Services.Audio.MoveEffects(VoicePresets.All[1].Effects);
        AssertOnlyForMe(app);
        Assert.Equal((0.5f, 0.3f), (app.Engine.Channels[Mic].Level, app.Engine.Channels[Mic].Me));

        // Not hearing oneself any more would make it pointless, and a jump to full level would hurt.
        app.Services.Audio.SetSend(Mic, AudioOutputs.Me, 0);
        app.Services.Audio.SaveSliders();
        AssertOnlyForMe(app);
        Assert.Equal(0.3f, app.Engine.Channels[Mic].Me);

        app.Services.Audio.SetOnlyForMe(false);
        var mix = new ChannelMix(0.5f, false, 0, 0.7f);
        Assert.Equal(mix, app.Services.Audio.Microphone);
        Assert.Equal(mix, app.Store.Stored.Audio.MicrophoneMix);
        Assert.Equal((0f, 0.7f), (app.Engine.Channels[Mic].Me, app.Engine.Channels[Mic].Others));
    }

    [AvaloniaFact]
    public async Task SettingsThatChangeElsewhereLeaveItOn()
    {
        using var app = await StartAsync();
        Begin(app);

        app.Settings.Save(settings => settings with { LowImpactMode = true });
        AssertOnlyForMe(app);
        app.Settings.Save(settings => WithMicrophone(settings, new() { Muted = true, Me = 0.2 }));
        AssertOnlyForMe(app);
        app.Settings.Save(settings => WithMicrophone(settings, new() { Muted = false }));
        AssertOnlyForMe(app);
        app.Services.Audio.SelectDevice(EndpointRole.Others, Speakers);
        app.Services.Audio.SelectDevice(EndpointRole.Others, null);
        app.Services.Audio.SelectDevice(EndpointRole.Others, TestApp.Cable);
        Dispatcher.UIThread.RunJobs();
        AssertOnlyForMe(app);
        SetStatus(app, EndpointRole.Others, EndpointProblem.NotPresent);
        AssertOnlyForMe(app);
        SetStatus(app, EndpointRole.Others, EndpointProblem.None);
        AssertOnlyForMe(app);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItEndsMutedWhenADeviceOfItChangesOrGoes(bool wasMuted)
    {
        (string Name, Action<TestApp> Happens)[] events =
        [
            ("the microphone is turned off", app => app.Services.Audio.SetMicrophoneOn(false)),
            ("another microphone", app => app.Services.Audio.SelectDevice(EndpointRole.Microphone, OtherMicrophone)),
            ("no microphone", app => app.Services.Audio.SelectDevice(EndpointRole.Microphone, null)),
            ("another output", app => app.Services.Audio.SelectDevice(EndpointRole.Me, Speakers)),
            ("no output", app => app.Services.Audio.SelectDevice(EndpointRole.Me, null)),
            ("speakers without hearing oneself", app => app.Services.Audio.SelectHearingWithoutMicrophone(Speakers)),
            ("the microphone is unplugged", app => SetStatus(app, EndpointRole.Microphone, EndpointProblem.NotPresent)),
            ("the output is unplugged", app => SetStatus(app, EndpointRole.Me, EndpointProblem.NotPresent)),
            ("the setup tries devices", app => app.Services.Audio.Trial = app.Settings.Current.Audio),
            ("everything is reset", app => app.Settings.Save(_ => new() { Audio = new() { Channels = new() { Microphone = new() { Muted = false } } } })),
        ];
        foreach (var (name, happens) in events)
        {
            using var app = await StartAsync();
            app.Services.Audio.SetMuted(Mic, wasMuted);
            Begin(app);

            happens(app);
            Dispatcher.UIThread.RunJobs();

            // Also when the device is back, and at the next start.
            for (var role = EndpointRole.Me; role <= EndpointRole.Microphone; role++)
            {
                SetStatus(app, role, EndpointProblem.None);
            }

            Assert.False(app.Services.Audio.IsOnlyForMe, name);
            Assert.False(app.Engine.WasMicrophoneHeard, name);
            Assert.True(app.Engine.Channels[Mic].Muted, name);
            Assert.True(app.Services.Audio.Microphone.Muted, name);
            Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted, name);
            Assert.True(app.Settings.Current == app.Store.Stored, name);
            Assert.True(app.Services.Notices.Text == Texts.OnlyForMe_Ended, name);
        }
    }

    [AvaloniaFact]
    public async Task ADeviceThatGoesWhileAConfigurationWaitsMutesAtOnce()
    {
        using var app = await StartAsync();
        Begin(app);
        app.Engine.HoldConfigure = new();

        app.Services.Audio.SelectDevice(EndpointRole.Me, Speakers);
        Assert.True(app.Engine.Channels[Mic].Muted);

        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Engine.WasMicrophoneHeard);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItEndsMutedWhenTheOutputIsSwitched(bool hearingStays)
    {
        using var app = new TestApp(TestApp.SetUp with { Outputs = new() { Order = [TestApp.Choose(TestApp.Headphones), TestApp.Choose(Speakers)] } });
        app.Catalog.Devices = [TestApp.Headphones with { IsDefaultForCalls = true }, Speakers, OtherOutput, TestApp.Cable, TestApp.Microphone];
        await app.StartAsync();
        await app.Services.Devices.Load();
        if (hearingStays)
        {
            app.Services.Audio.SelectDevice(EndpointRole.Me, OtherOutput);
            Dispatcher.UIThread.RunJobs();
        }

        app.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, HotkeySetting.For(Chord.Parse("F8")));
        Begin(app);

        app.Hotkeys.Press("F8");
        Dispatcher.UIThread.RunJobs();
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);

        Assert.Equal(Speakers.Id, Assert.Single(app.WindowsOutput.Changes).Id);
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.StartsWith(Texts.OnlyForMe_Ended, app.Services.Notices.Text, StringComparison.Ordinal);
    }

    // The notice of the switch comes a moment after that of the mute, and only one is shown.
    [AvaloniaFact]
    public async Task ThatTheUserIsMutedIsSaidTogetherWithTheSwitch()
    {
        using var app = new TestApp(TestApp.SetUp with { Outputs = new() { Order = [TestApp.Choose(TestApp.Headphones), TestApp.Choose(Speakers)] } });
        app.Catalog.Devices = [TestApp.Headphones with { IsDefaultForCalls = true }, Speakers, TestApp.Cable, TestApp.Microphone];
        await app.StartAsync();
        await app.Services.Devices.Load();
        app.Services.Audio.SetSend(Mic, AudioOutputs.Me, 1);
        Begin(app);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Elsewhere);
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);

        Assert.Equal($"{Texts.OnlyForMe_Ended} {Texts.Outputs_HearYourselfOff.With("Speakers")}", app.Services.Notices.Text);
        Assert.Equal(0, app.Engine.Channels[Mic].Me);
        Assert.False(app.Engine.WasMicrophoneHeard);
    }

    [AvaloniaTheory]
    [InlineData("page")]
    [InlineData("setup")]
    [InlineData("minimised")]
    [InlineData("hidden")]
    [InlineData("closed")]
    public async Task ItEndsWhenThePageOrTheWindowIsLeft(string way)
    {
        using var app = await StartAsync();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
        Begin(app);

        switch (way)
        {
            case "page":
                app.Services.NavigateTo(AppPage.Soundboard);
                break;
            case "setup":
                app.Services.NavigateTo(AppPage.Setup);
                break;
            case "minimised":
                window.WindowState = WindowState.Minimized;
                break;
            case "hidden":
                window.Hide();
                break;
            default:
                window.Close();
                break;
        }

        Dispatcher.UIThread.RunJobs();

        // The setup mutes for as long as it tries devices, which is no end of this.
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.False(app.Services.Audio.Microphone.Muted && way != "setup");
        Assert.False(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.Equal(0, app.Engine.Channels[Mic].Me);
        Assert.Null(app.Services.Notices.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task QuittingDoesNotLetOthersHearAnythingAndTheNextStartIsAsBefore()
    {
        using var app = await StartAsync();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
        Begin(app);

        // As the app does it: the audio goes first, then the window.
        app.Services.Audio.Dispose();
        window.Close();
        app.Services.Audio.SetOnlyForMe(false);
        app.Services.Audio.SetMuted(Mic, false);
        app.Quit();
        Assert.False(app.Engine.WasMicrophoneHeard);

        using var next = new TestApp(store: new(app.Store.Stored), directory: app.Directory);
        next.Services.Audio.Start();
        Assert.False(next.Services.Audio.IsOnlyForMe);
        Assert.True(next.Engine.IsMicrophoneHeard);
        Assert.False(next.Engine.IsMicrophoneHeardByUser);
    }

    [AvaloniaFact]
    public async Task ItNeedsTheMicrophoneAndTheOutput()
    {
        (string Name, Action<TestApp> Happens)[] events =
        [
            ("off", app => app.Services.Audio.SetMicrophoneOn(false)),
            ("no microphone", app => app.Services.Audio.SelectDevice(EndpointRole.Microphone, null)),
            ("no output", app => app.Services.Audio.SelectDevice(EndpointRole.Me, null)),
            ("unplugged", app => SetStatus(app, EndpointRole.Microphone, EndpointProblem.NotPresent)),
            ("output unplugged", app => SetStatus(app, EndpointRole.Me, EndpointProblem.NotPresent)),
            ("setup", app => app.Services.Audio.Trial = app.Settings.Current.Audio),
        ];
        foreach (var (name, happens) in events)
        {
            using var app = await StartAsync();
            Assert.True(app.Services.Audio.CanBeOnlyForMe);
            happens(app);
            Dispatcher.UIThread.RunJobs();
            Assert.False(app.Services.Audio.CanBeOnlyForMe, name);
            var calls = app.Engine.Calls.Count;

            app.Services.Audio.SetOnlyForMe(true);

            Assert.False(app.Services.Audio.IsOnlyForMe, name);
            Assert.Equal(calls, app.Engine.Calls.Count);
            Assert.Null(app.Services.Notices.Text);
        }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task WhateverHappensOthersHearNothing(int seed)
    {
        var random = new Random(seed);
        using var app = await StartAsync();
        var audio = app.Services.Audio;
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.TryEdit(library => library.SetSoundPlay(sound, SoundPlaySettings.Default with { MuteMicrophone = true }));
        var notices = 0;
        audio.OnlyForMeEnded += (_, _) => notices++;

        // Each says whether the user asks for its end, and by that for being heard again.
        (string Name, bool Ends, Action Do)[] events =
        [
            ("begin", false, () => audio.SetOnlyForMe(true)),
            ("begin", false, () => audio.SetOnlyForMe(true)),
            ("begin", false, () => audio.SetOnlyForMe(true)),
            ("end", true, () => audio.SetOnlyForMe(false)),
            ("mute", false, () => audio.SetMuted(Mic, !audio.Microphone.Muted)),
            ("unmute", false, () => audio.SetMuted(Mic, false)),
            ("silence", false, () => audio.AreSoundsSilenced = !audio.AreSoundsSilenced),
            ("play", false, () => app.Services.Playback.Play(sound)),
            ("stop", false, () => app.Engine.StopAllSounds()),
            ("level", false, () => audio.SetLevel(Mic, random.NextDouble())),
            ("others", false, () => audio.SetSend(Mic, AudioOutputs.Others, random.Next(3) / 2.0)),
            ("me", false, () => audio.SetSend(Mic, AudioOutputs.Me, random.Next(3) / 2.0)),
            ("effects", false, () => audio.MoveEffects(audio.Voice.ChosenEffects with { Gain = random.Next(9) })),
            ("preset", false, () => audio.ChangeVoice(voice => voice with { On = !voice.IsOn })),
            ("save", false, audio.SaveSliders),
            ("microphone", false, () => audio.SetMicrophoneOn(!audio.IsMicrophoneOn)),
            ("on", false, () => audio.SetMicrophoneOn(true)),
            ("on", false, () => audio.SetMicrophoneOn(true)),
            ("other microphone", false, () => audio.SelectDevice(EndpointRole.Microphone, random.Next(2) == 0 ? OtherMicrophone : TestApp.Microphone)),
            ("other output", false, () => audio.SelectDevice(EndpointRole.Me, random.Next(2) == 0 ? Speakers : TestApp.Headphones)),
            ("other cable", false, () => audio.SelectDevice(EndpointRole.Others, random.Next(2) == 0 ? Speakers : TestApp.Cable)),
            ("lost", false, () => SetStatus(app, (EndpointRole)random.Next(3), EndpointProblem.NotPresent)),
            ("back", false, () => SetStatus(app, (EndpointRole)random.Next(3), EndpointProblem.None)),
            ("switched", false, audio.EndOnlyForMeMuted),
            ("trial", false, () => audio.Trial = random.Next(4) == 0 ? app.Settings.Current.Audio : null),
            ("settings", false, () => app.Settings.Save(settings => settings with { LowImpactMode = !settings.LowImpactMode })),
            ("wait", false, () => app.Engine.HoldConfigure ??= new()),
            ("go on", false, () =>
            {
                app.Engine.HoldConfigure?.SetResult();
                app.Engine.HoldConfigure = null;
            }),
        ];

        var was = 0;
        var log = new List<string>();
        for (var i = 0; i < 1500; i++)
        {
            var (name, ends, happens) = events[random.Next(events.Length)];
            var (isOn, before) = (audio.IsOnlyForMe, notices);
            log.Add(name);
            var wasHeard = app.Engine.IsMicrophoneHeard;
            app.Engine.WatchMicrophone();
            happens();
            if (random.Next(2) == 0)
            {
                Dispatcher.UIThread.RunJobs();
            }

            // On the way from one silent state to another too.
            var trail = string.Join(", ", log.TakeLast(12));
            Assert.True(wasHeard || app.Engine.IsMicrophoneHeard || !app.Engine.WasMicrophoneHeard, trail);
            if (isOn)
            {
                was++;
                Assert.True(ends || !app.Engine.WasMicrophoneHeard, trail);
            }

            if (audio.IsOnlyForMe)
            {
                Assert.True(app.Engine.Channels[Mic] is { Muted: false, Others: 0, Me: > 0 }, trail);
            }
            else if (isOn && !ends)
            {
                // By a mute or by itself: muted and saved so. Said only if it was by itself, and once.
                Assert.True(app.Engine.Channels[Mic].Muted && audio.Microphone.Muted && app.Settings.Current.Audio.MicrophoneMix.Muted, trail);
                Assert.Equal(name is "mute" or "unmute" ? before : before + 1, notices);
            }

            if (!audio.IsOnlyForMe)
            {
                var mix = audio.Microphone;
                var channel = app.Engine.Channels[Mic];
                Assert.True((mix with { Muted = mix.Muted || audio.SilencedBySound }) == new ChannelMix(channel.Level, channel.Muted, channel.Me, channel.Others), trail);
            }
        }

        // The test is worth nothing if it was hardly ever on.
        Assert.True(was > 100, $"It was on for {was} events.");
        Assert.True(notices > 5, $"It ended by itself {notices} times.");
        app.Engine.HoldConfigure?.SetResult();
        app.Engine.HoldConfigure = null;
        audio.SaveSliders();
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Settings.Current == app.Store.Stored);
    }

    private static AudioDeviceInfo OtherOutput { get; } =
        new("{0.0.0.00000000}.{headset}", "Headset", AudioDeviceDirection.Render, 48000, 2);

    private static async Task<TestApp> StartAsync()
    {
        var app = new TestApp();
        await app.StartAsync();
        return app;
    }

    // From now on others must not hear the microphone.
    private static void Begin(TestApp app)
    {
        app.Services.Audio.SetOnlyForMe(true);
        app.Engine.WatchMicrophone();
        AssertOnlyForMe(app);
    }

    private static void AssertOnlyForMe(TestApp app)
    {
        Assert.True(app.Services.Audio.IsOnlyForMe);
        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.True(app.Engine.IsMicrophoneHeardByUser);
        Assert.Equal(0, app.Engine.Channels[Mic].Others);
    }

    private static void SetStatus(TestApp app, EndpointRole role, EndpointProblem problem)
    {
        app.Engine.SetStatus(app.Engine.GetEndpointStatus(role) with
        {
            Problem = problem,
            State = problem == EndpointProblem.None ? EndpointState.Running : EndpointState.Waiting,
        });
        Dispatcher.UIThread.RunJobs();
    }

    private static AppSettings WithMicrophone(AppSettings settings, ChannelSettings microphone) =>
        settings with { Audio = settings.Audio with { Channels = settings.Audio.Channels with { Microphone = microphone } } };
}
