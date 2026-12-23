using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Hotkeys;
using SoundNation.App.ViewModels;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class HotkeyServiceTests
{
    [AvaloniaFact]
    public async Task ASoundsHotkeyPlaysItAndTheKeyboardIsLeftAloneBefore()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Mode = PlayMode.Hold });
        Assert.False(app.Hotkeys.IsStarted);

        Set(app, sound, "Ctrl+Numpad1");
        app.Hotkeys.Press("Ctrl+Numpad1");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
        app.Hotkeys.Release("Ctrl+Numpad1");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task TheProgramsOwnHotkeysDoWhatTheySay()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        Set(app, HotkeyAction.StopAll, "F5");
        Set(app, HotkeyAction.MuteMicrophone, "F6");
        Set(app, HotkeyAction.HearYourself, "F7");

        app.Services.Playback.Play(sound);
        Press(app, "F5");
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        // The tone is only for the user.
        Press(app, "F6");
        Assert.True(app.Engine.Channels[EngineChannel.Microphone].Muted);
        var voices = new VoiceInfo[48];
        Assert.Equal(1, app.Engine.GetVoices(voices));
        Assert.Equal((AudioOutputs.Me, 0L), (voices[0].PlayingOn, voices[0].Tag));
        Press(app, "F6");
        Assert.False(app.Engine.Channels[EngineChannel.Microphone].Muted);

        Press(app, "F7");
        Assert.Equal(1, app.Services.Audio.Microphone.Me);
        Press(app, "F7");
        Assert.Equal(0, app.Services.Audio.Microphone.Me);
    }

    [AvaloniaFact]
    public async Task TheVoiceChangerIsSwitchedExceptDuringTheSetup()
    {
        using var app = new TestApp();
        await app.StartAsync();
        Set(app, HotkeyAction.VoiceChanger, "F8");
        app.Changer.Show(VoiceChangingState.Off);
        var adjusted = new List<HotkeyAction>();
        app.Services.Hotkeys.Adjusted += (_, action) => adjusted.Add(action);

        Press(app, "F8");
        Assert.True(app.Changer.IsOn);
        app.Services.Audio.Trial = app.Settings.Current.Audio;
        Press(app, "F8");
        app.Services.Audio.Trial = null;
        Press(app, "F8");

        // What is heard is told by the voice changer, not by the key.
        Assert.Equal(["On", "Off"], app.Changer.Calls);
        Assert.Equal([HotkeyAction.VoiceChanger, HotkeyAction.VoiceChanger], adjusted);
        Assert.Empty(app.Engine.PlayedClips);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(VoiceChangingState.NoEngine, nameof(Texts.Hotkey_NoVoiceEngine))]
    [InlineData(VoiceChangingState.PreparingEngine, nameof(Texts.VoiceChanger_Preparing))]
    [InlineData(VoiceChangingState.NoVoice, nameof(Texts.Hotkey_NoVoice))]
    internal async Task AVoiceChangerThatCannotBeOnSaysWhatIsMissing(VoiceChangingState state, string expected)
    {
        using var app = new TestApp();
        await app.StartAsync();
        Set(app, HotkeyAction.VoiceChanger, "F8");
        app.Changer.Show(state);
        AppPage? opened = null;
        app.Services.Navigator = page => opened = page;

        Press(app, "F8");

        Assert.Empty(app.Changer.Calls);
        Assert.Equal(Texts.ResourceManager.GetString(expected, null), app.Services.Notices.Text);
        app.Services.Notices.ActCommand.Execute(null);
        Assert.Equal(AppPage.Microphone, opened);
    }

    [AvaloniaFact]
    public async Task WhatOthersHearOfTheVoiceIsToldToTheUserAlone()
    {
        using var app = new TestApp();
        await app.StartAsync();
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        foreach (var cue in Enum.GetValues<VoiceCue>())
        {
            app.Changer.Raise(cue);
            Assert.Equal(cue == VoiceCue.Lost ? Texts.VoiceNotice_Lost : null, app.Services.Notices.Text);
        }

        Assert.All(app.Engine.Played, options => Assert.Equal(0, options.OthersSend));
        var tones = app.Engine.PlayedClips;
        Assert.Equal(3, tones.Select(tone => string.Join(' ', tone.ToArray())).Distinct().Count());
        Assert.All(tones, tone =>
        {
            Assert.InRange(tone.Duration.TotalSeconds, 0.1, 0.3);
            Assert.InRange(tone.ToArray().Max(), 0.09f, 0.1001f);
        });

        // The tone for a microphone that is muted says it: nobody hears them.
        Set(app, HotkeyAction.MuteMicrophone, "F6");
        Press(app, "F6");
        Assert.Same(tones[2], tones[3]);

        // So it is when the changed voice goes while the microphone is muted, which is what a profile does that goes by itself.
        app.Changer.Raise(VoiceCue.Real);
        Assert.Same(tones[2], tones[4]);

        app.Settings.Save(settings => settings with { Hotkeys = settings.Hotkeys with { MuteTones = false } });
        app.Services.Notices.Dismiss();
        app.Changer.Raise(VoiceCue.Lost);
        Assert.Equal(5, tones.Count);
        Assert.Equal(Texts.VoiceNotice_Lost, app.Services.Notices.Text);
    }

    // The engine starts again by itself. What is said about something else stays.
    [AvaloniaFact]
    public async Task ThatTheVoiceIsGoneIsNotSaidAnyLongerOnceItIsBack()
    {
        using var app = new TestApp();
        await app.StartAsync();
        foreach (var cue in new[] { VoiceCue.Changed, VoiceCue.Real })
        {
            app.Changer.Raise(VoiceCue.Lost);
            Assert.NotNull(app.Services.Notices.Text);
            app.Changer.Raise(cue);
            Assert.Null(app.Services.Notices.Text);

            app.Services.Notices.Show("Else");
            app.Changer.Raise(cue);
            Assert.Equal("Else", app.Services.Notices.Text);
        }
    }

    [AvaloniaFact]
    public async Task AMicrophoneThatIsOffIsNotTurnedOnByItsHotkey()
    {
        using var app = new TestApp();
        await app.StartAsync();
        app.Services.Audio.SetMicrophoneOn(false);
        Set(app, HotkeyAction.MuteMicrophone, "F6");

        Press(app, "F6");

        Assert.False(app.Services.Audio.Microphone.Muted);
        Assert.Contains("off", app.Services.Notices.Text, StringComparison.Ordinal);
        Assert.False(app.Engine.IsMicrophoneOpen);
    }

    [AvaloniaFact]
    public async Task TurnedOffOnlyTheHotkeyThatTurnsThemOnWorks()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        Set(app, sound, "F5");
        Set(app, HotkeyAction.Pause, "F6");

        Press(app, "F6");
        Assert.True(app.Services.Hotkeys.IsPaused);
        Press(app, "F5");
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        Press(app, "F6");
        Press(app, "F5");
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task AHotkeyMovesToWhatItIsSetForLast()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Siren", "Airhorn");
        var hotkeys = app.Services.Hotkeys;
        Set(app, HotkeyAction.StopAll, "F5");

        Assert.Equal(HotkeyAction.StopAll, hotkeys.FindOwner(Chord.Parse("F5"), sounds[0]));
        Assert.Null(hotkeys.FindOwner(Chord.Parse("F5"), HotkeyAction.StopAll));
        Set(app, sounds[0], "F5");
        Assert.Null(hotkeys.Get(HotkeyAction.StopAll));
        Set(app, sounds[1], "F5");
        Assert.Null(hotkeys.Get(sounds[0]));
        Set(app, HotkeyAction.Pause, "F5");
        Assert.Null(hotkeys.Get(sounds[1]));
        Assert.Equal(1, app.Hotkeys.Map.Count);
    }

    [AvaloniaFact]
    public async Task WhatDoesNotWorkIsKnown()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Siren", "Airhorn");
        var hotkeys = app.Services.Hotkeys;
        app.Hotkeys.HeldElsewhere.Add(Chord.Parse("F5"));

        // As a file edited by hand may have it.
        app.Services.Session.Library!.SetSoundHotkey(sounds[0], new() { Keys = "F5", Reserved = true });
        app.Services.Session.Library!.SetSoundHotkey(sounds[1], new() { Keys = "F5" });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((HotkeyProblem.HeldElsewhere, HotkeyProblem.Duplicate), (hotkeys.GetProblem(sounds[0]), hotkeys.GetProblem(sounds[1])));

        // To keep it from other programs is no wish to take it from the other sound.
        Assert.True(hotkeys.Set(sounds[1], hotkeys.Get(sounds[1])! with { Reserved = true }));
        Assert.NotNull(hotkeys.Get(sounds[0]));
        Assert.Equal(HotkeyProblem.Duplicate, hotkeys.GetProblem(sounds[1]));

        app.Hotkeys.Block("game.exe");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("game.exe", hotkeys.BlockedBy);
    }

    [AvaloniaFact]
    public async Task ACaptureTellsWhatIsPressedUntilItEnds()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var captured = new List<string>();

        using (app.Services.Hotkeys.BeginCapture(chord => captured.Add(HotkeyText.Format(chord))))
        {
            app.Hotkeys.Press("Ctrl+Mouse4");
            Dispatcher.UIThread.RunJobs();

            // Pressed before the end, and too late.
            app.Hotkeys.Press("F6");
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Ctrl + Mouse 4 (back)"], captured);
        Assert.False(app.Hotkeys.IsCapturing);
    }

    [AvaloniaFact]
    public async Task WhatIsWrongWithAHotkeySetDuringACaptureIsToldAfterIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var hotkeys = app.Services.Hotkeys;
        var problem = HotkeyProblem.None;
        hotkeys.Changed += (_, _) => problem = hotkeys.GetProblem(HotkeyAction.StopAll);
        app.Hotkeys.HeldElsewhere.Add(Chord.Parse("F5"));

        using (hotkeys.BeginCapture(_ => { }))
        {
            hotkeys.Set(HotkeyAction.StopAll, HotkeySetting.For(Chord.Parse("F5"), reserved: true));
            Assert.Equal(HotkeyProblem.None, problem);
        }

        Assert.Equal(HotkeyProblem.HeldElsewhere, problem);
    }

    [AvaloniaFact]
    public void AHotkeyIsShortOnATile()
    {
        Assert.Equal("Ctrl+F6", HotkeyText.FormatShort(Chord.Parse("Ctrl+F6")));
        Assert.Equal("Shift+Mouse 4", HotkeyText.FormatShort(Chord.Parse("Shift+Mouse4")));
        Assert.Equal("", HotkeyText.FormatShort(default));
    }

    [AvaloniaFact]
    public async Task WithoutAKeyboardToListenToTheAppGoesOn()
    {
        using var app = new TestApp();
        app.Hotkeys.FailWith = new InvalidOperationException("No.");
        await app.StartAsync();

        Set(app, HotkeyAction.StopAll, "F5");

        Assert.NotNull(app.Services.Hotkeys.Failure);
        Assert.Null(app.Services.Hotkeys.BeginCapture(_ => { }));
        app.Quit();
        Assert.True(app.Hotkeys.IsDisposed);
    }

    [AvaloniaFact]
    public async Task APressOnItsWayWhileHotkeysAreTurnedOffOrChosenDoesNothing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        Set(app, HotkeyAction.MuteMicrophone, "F5");
        Set(app, HotkeyAction.Pause, "F6");
        app.Services.Audio.SetMuted(EngineChannel.Microphone, true);

        app.Hotkeys.Press("F6");
        app.Hotkeys.Press("F5");
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Engine.Channels[EngineChannel.Microphone].Muted);

        app.Services.Hotkeys.IsPaused = false;
        app.Hotkeys.Press("F5");
        using (app.Services.Hotkeys.BeginCapture(_ => { }))
        {
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(app.Engine.Channels[EngineChannel.Microphone].Muted);
    }

    [AvaloniaFact]
    public async Task TheOldKeyDoesNotStopWhatTheNewOneHolds()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Siren"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Mode = PlayMode.Hold, Loop = true });
        Set(app, sound, "F5");

        app.Hotkeys.Press("F5");
        Dispatcher.UIThread.RunJobs();
        Set(app, sound, "F6");
        app.Hotkeys.Press("F6");
        app.Hotkeys.Release("F5");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        app.Hotkeys.Release("F6");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task WhereNoReleaseArrivesTheNextPressStopsAHeldSound()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Siren"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Mode = PlayMode.Hold, Loop = true });
        app.Services.Hotkeys.Set(sound, HotkeySetting.For(Chord.Parse("F5"), reserved: true));
        Dispatcher.UIThread.RunJobs();
        app.Hotkeys.IsBlocked = true;

        Press(app, "F5");
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
        Press(app, "F5");
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task AHotkeyIsNotTakenAwayForASoundThatIsGone()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Siren"))[0];
        Set(app, HotkeyAction.StopAll, "F5");
        app.Services.Session.Library!.RemoveSounds([sound]);

        Assert.False(app.Services.Hotkeys.Set(sound, HotkeySetting.For(Chord.Parse("F5"))));
        Assert.NotNull(app.Services.Hotkeys.Get(HotkeyAction.StopAll));
    }

    private static void Set(TestApp app, HotkeyTarget target, string chord)
    {
        Assert.True(app.Services.Hotkeys.Set(target, HotkeySetting.For(Chord.Parse(chord))));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(TestApp app, string chord)
    {
        app.Hotkeys.Press(chord);
        Dispatcher.UIThread.RunJobs();
        app.Hotkeys.Release(chord);
        Dispatcher.UIThread.RunJobs();
    }
}
