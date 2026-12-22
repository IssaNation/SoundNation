using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The hotkeys for the volume of other apps.
/// </summary>
public sealed class MixerHotkeyTests
{
    // So long that nothing goes on by itself while a test runs.
    private static readonly TimeSpan Never = TimeSpan.FromHours(1);

    [AvaloniaTheory]
    [InlineData(HotkeyAction.GameLouder, MixerChannel.Game, 55)]
    [InlineData(HotkeyAction.GameQuieter, MixerChannel.Game, 45)]
    [InlineData(HotkeyAction.ChatLouder, MixerChannel.Chat, 55)]
    [InlineData(HotkeyAction.ChatQuieter, MixerChannel.Chat, 45)]
    [InlineData(HotkeyAction.MediaLouder, MixerChannel.Media, 55)]
    [InlineData(HotkeyAction.MediaQuieter, MixerChannel.Media, 45)]
    [InlineData(HotkeyAction.OtherLouder, MixerChannel.Other, 55)]
    [InlineData(HotkeyAction.OtherQuieter, MixerChannel.Other, 45)]
    public void OnePressIsOneStepOfItsChannel(HotkeyAction action, MixerChannel channel, int percent)
    {
        using var app = Create(action);
        foreach (var each in Enum.GetValues<MixerChannel>())
        {
            app.Mixer.SetChannel(each, new(50, IsMuted: true));
        }

        Press(app);
        Release(app);

        Assert.All(Enum.GetValues<MixerChannel>(), each => Assert.Equal(new(each == channel ? percent : 50, IsMuted: true), app.Mixer.State[each]));
        Assert.Equal(0, app.Mixer.State.Balance);
    }

    [AvaloniaTheory]
    [InlineData(HotkeyAction.GameLouder, 97, 100)]
    [InlineData(HotkeyAction.GameQuieter, 3, 0)]
    public void ALevelStopsAtItsEnds(HotkeyAction action, int from, int to)
    {
        using var app = Create(action);
        app.Mixer.SetChannel(MixerChannel.Game, new(from, IsMuted: false));

        Press(app);
        Press(app);

        Assert.Equal(to, app.Mixer.State[MixerChannel.Game].Percent);
    }

    [AvaloniaTheory]
    [InlineData(HotkeyAction.BalanceToGame, 0, -5)]
    [InlineData(HotkeyAction.BalanceToChat, 0, 5)]
    [InlineData(HotkeyAction.BalanceToGame, -98, -100)]
    [InlineData(HotkeyAction.BalanceToChat, 98, 100)]
    public void TheBalanceGoesToOneSide(HotkeyAction action, int from, int to)
    {
        using var app = Create(action);
        app.Mixer.SetBalance(from);

        Press(app);

        Assert.Equal(to, app.Mixer.State.Balance);
    }

    [AvaloniaFact]
    public void MuteEverythingGoesOnAndOffAndNeverRepeats()
    {
        using var app = Create(HotkeyAction.MuteEverything);

        Press(app);
        Assert.True(app.Mixer.State.IsAllMuted);
        Assert.False(app.Services.Hotkeys.IsRepeating);
        Release(app);
        Press(app);
        Assert.False(app.Mixer.State.IsAllMuted);
    }

    [AvaloniaFact]
    public async Task AHeldKeyGoesOnToTheEnd()
    {
        using var app = Create(HotkeyAction.GameQuieter);
        app.Services.Hotkeys.RepeatDelay = app.Services.Hotkeys.RepeatInterval = TimeSpan.FromMilliseconds(1);

        app.Hotkeys.Press("F6");
        await TestApp.WaitUntilAsync(() => app.Mixer.State[MixerChannel.Game].Percent == 0);
        Release(app);

        Assert.False(app.Services.Hotkeys.IsRepeating);
    }

    public static TheoryData<string> Ends => ["release", "off", "rebound", "removed", "choosing", "elevated", "quit"];

    [AvaloniaTheory]
    [MemberData(nameof(Ends))]
    public void ItNeverGoesOnLongerThanItShould(string end)
    {
        using var app = Create(HotkeyAction.GameLouder);
        var hotkeys = app.Services.Hotkeys;
        Press(app);
        Assert.True(hotkeys.IsRepeating);

        switch (end)
        {
            case "release":
                app.Hotkeys.Release("F6");
                break;
            case "off":
                hotkeys.IsPaused = true;
                break;
            case "rebound":
                hotkeys.Set(HotkeyAction.GameLouder, HotkeySetting.For(Chord.Parse("F7")));
                break;
            case "removed":
                hotkeys.Set(HotkeyAction.GameLouder, null);
                break;
            case "choosing":
                using (hotkeys.BeginCapture(_ => { }))
                {
                }

                break;
            case "elevated":
                app.Hotkeys.Block("game.exe");
                break;
            default:
                hotkeys.Dispose();
                break;
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(hotkeys.IsRepeating);
    }

    [AvaloniaFact]
    public void TheLastOfTwoHeldKeysCounts()
    {
        using var app = Create(HotkeyAction.GameLouder);
        app.Services.Hotkeys.Set(HotkeyAction.ChatLouder, HotkeySetting.For(Chord.Parse("F7")));
        Press(app);
        app.Hotkeys.Press("F7");
        Dispatcher.UIThread.RunJobs();

        Release(app);
        Assert.True(app.Services.Hotkeys.IsRepeating);
        app.Hotkeys.Release("F7");
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Services.Hotkeys.IsRepeating);
    }

    [AvaloniaFact]
    public void WhereNoReleaseArrivesAPressIsOnlyOneStep()
    {
        using var app = Create(HotkeyAction.GameQuieter, reserved: true);
        app.Hotkeys.IsBlocked = true;

        Press(app);

        Assert.Equal(95, app.Mixer.State[MixerChannel.Game].Percent);
        Assert.False(app.Services.Hotkeys.IsRepeating);
    }

    [AvaloniaFact]
    public void ItTellsWhatChangedAfterItDid()
    {
        using var app = Create(HotkeyAction.MuteMicrophone);
        app.Services.Audio.Start();
        app.Services.Hotkeys.Set(HotkeyAction.StopAll, HotkeySetting.For(Chord.Parse("F7")));
        var adjusted = new List<(HotkeyAction, bool)>();
        app.Services.Hotkeys.Adjusted += (_, action) => adjusted.Add((action, app.Services.Audio.Microphone.Muted));

        Press(app);
        app.Hotkeys.Press("F7");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([(HotkeyAction.MuteMicrophone, true)], adjusted);

        // Nothing changes when the microphone is off.
        app.Services.Audio.SetMicrophoneOn(false);
        Press(app);
        Assert.Single(adjusted);
    }

    // An app with one hotkey, F6.
    private static TestApp Create(HotkeyAction action, bool reserved = false)
    {
        var app = new TestApp();
        app.Services.Hotkeys.RepeatDelay = Never;
        Assert.True(app.Services.Hotkeys.Set(action, HotkeySetting.For(Chord.Parse("F6"), reserved)));
        app.Services.Hotkeys.Start();
        Dispatcher.UIThread.RunJobs();
        return app;
    }

    private static void Press(TestApp app)
    {
        app.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();
    }

    private static void Release(TestApp app)
    {
        app.Hotkeys.Release("F6");
        Dispatcher.UIThread.RunJobs();
    }
}
