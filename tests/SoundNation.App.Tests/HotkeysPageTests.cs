using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Hotkeys;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The Hotkeys page in the window.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class HotkeysPageTests
{
    [AvaloniaFact]
    public async Task TheSwitchesAreWhatTheSettingsSayAndFollowThem()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Hotkeys);
        var hotkeys = bench.App.Services.Hotkeys;
        hotkeys.Set(HotkeyAction.Pause, HotkeySetting.For(Chord.Parse("F8")));
        Assert.True(bench.Find<ToggleSwitch>("OnSwitch").IsChecked);

        bench.Find<ToggleSwitch>("OnSwitch").IsChecked = false;
        Assert.True(hotkeys.IsPaused);
        bench.App.Hotkeys.Press("F8");
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.Find<ToggleSwitch>("OnSwitch").IsChecked);

        bench.Find<ToggleSwitch>("MuteTonesSwitch").IsChecked = false;
        Assert.False(bench.App.Settings.Current.Hotkeys.EffectiveMuteTones);

        Assert.True(bench.Find<ToggleSwitch>("ShowChangesSwitch").IsChecked);
        bench.Find<ToggleSwitch>("ShowChangesSwitch").IsChecked = false;
        Assert.False(bench.App.Settings.Current.Hotkeys.EffectiveShowChanges);
    }

    [AvaloniaFact]
    public async Task EveryActionOfTheProgramHasABox()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Hotkeys);

        var boxes = bench.Window.GetVisualDescendants().OfType<HotkeyBox>().Select(box => ((HotkeyBoxViewModel)box.DataContext!).SetName);

        Assert.Equal(HotkeyService.Actions.Select(action => $"Set hotkey for {bench.App.Services.Hotkeys.NameOf(action)}").Order(), boxes.Order());
    }

    [AvaloniaFact]
    public async Task ItSaysWhereHotkeysDoNotWork()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Hotkeys);
        Assert.False(bench.Find<TextBlock>("BlockedText").IsVisible);

        bench.App.Hotkeys.Block("game.exe");
        Dispatcher.UIThread.RunJobs();

        Assert.StartsWith("game.exe runs as administrator.", bench.Find<TextBlock>("BlockedText").Text, StringComparison.Ordinal);
        Assert.False(bench.Find<TextBlock>("FailureText").IsVisible);
    }

    [AvaloniaFact]
    public async Task SoundsWithAHotkeyAreListedByNameAndStayUntilThePageIsLeft()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.App.StartAsync();
        var ids = await bench.App.AddSoundsAsync("Quack", "airhorn", "Crickets");
        await bench.ShowAsync(AppPage.Hotkeys);
        Assert.True(bench.Find<StackPanel>("EmptyPanel").IsVisible);

        Set(bench, ids[0], "F5");
        Set(bench, ids[1], "F6");
        Assert.Equal(["airhorn", "Quack"], Names(bench));
        Assert.False(bench.Find<StackPanel>("EmptyPanel").IsVisible);

        // One that loses its hotkey to another can get a new one here.
        var row = Page(bench).Sounds[0];
        Set(bench, HotkeyAction.StopAll, "F6");
        Assert.Same(row, Page(bench).Sounds[0]);
        Assert.Equal("None", row.Hotkey.Text);

        bench.App.Services.NavigateTo(AppPage.Soundboard);
        bench.App.Services.NavigateTo(AppPage.Hotkeys);
        Assert.Equal(["Quack"], Names(bench));

        bench.App.Services.Session.TryEdit(library => library.RemoveSounds([ids[0]]));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(Names(bench));
        bench.Press("OpenSoundboardButton");
        Assert.IsType<SoundboardPageViewModel>(bench.Page);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavingThePageEndsTheChoice(bool withNavigation)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Hotkeys);
        Capture(bench, "MuteBox");
        Assert.True(bench.App.Hotkeys.IsCapturing);

        if (withNavigation)
        {
            bench.App.Services.NavigateTo(AppPage.Soundboard);
        }
        else
        {
            bench.Window.Hide();
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.App.Hotkeys.IsCapturing);
    }

    [AvaloniaFact]
    public async Task KeysThatTheWindowUsesCanBeChosen()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Hotkeys);
        var box = Capture(bench, "HearYourselfBox");
        var set = box.FindControl<Button>("SetButton")!;

        bench.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        bench.App.Hotkeys.Press("Tab");
        Dispatcher.UIThread.RunJobs();
        bench.Window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(set.IsFocused);
        Assert.Equal("Tab", bench.App.Services.Hotkeys.Get(HotkeyAction.HearYourself)!.Keys);
        Assert.Equal("Tab", bench.App.Hotkeys.Map.Bindings.Single().Chord.ToString());
    }

    [AvaloniaFact]
    public async Task ALibraryThatCannotBeChangedKeepsItsHotkeysAndSaysWhy()
    {
        using var first = new TestApp(SetupBench.Done);
        await first.StartAsync();
        var id = (await first.AddSoundsAsync("Airhorn"))[0];
        first.Services.Hotkeys.Set(id, HotkeySetting.For(Chord.Parse("F6")));
        await first.Services.Session.Library!.FlushAsync(TestContext.Current.CancellationToken);

        // The first copy has the library open, so this one can only read it.
        using var app = new TestApp(SetupBench.Done, directory: first.Directory);
        await app.StartAsync();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Hotkeys);
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<FAItemsRepeater>().Single(list => list.Name == "SoundList").BringIntoView();
        SoundboardDriver.Settle();
        var boxes = window.GetVisualDescendants().OfType<HotkeyBox>().ToList();

        Assert.Equal(app.Services.Session.EditObstacle, window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "SoundObstacleText").Text);
        Assert.False(boxes[^1].FindControl<Button>("SetButton")!.IsEffectivelyEnabled);
        Assert.False(boxes[^1].FindControl<Button>("ClearButton")!.IsEffectivelyEnabled);
        Assert.True(boxes[0].FindControl<Button>("SetButton")!.IsEffectivelyEnabled);

        // It cannot give its hotkey away either.
        var box = (HotkeyBoxViewModel)boxes[0].DataContext!;
        box.BeginCapture();
        app.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal($"Airhorn has it. {app.Services.Session.EditObstacle}", box.Note);
        Assert.Equal("None", box.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ManySoundsHaveControlsOnlyWhereTheyCanBeSeen()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.App.StartAsync();
        await bench.App.AddSoundsAsync([.. Enumerable.Range(1, 200).Select(i => $"Sound {i:000}")]);
        bench.App.Services.Session.TryEdit(library =>
        {
            foreach (var (sound, index) in library.Snapshot.Sounds.Select((sound, index) => (sound, index)).ToList())
            {
                var modifiers = (HotkeyModifiers)(index / 24);
                library.SetSoundHotkey(sound.Id, HotkeySetting.For(Chord.ForKey(Chord.Parse($"F{(index % 24) + 1}").Key, modifiers)));
            }
        });
        await bench.ShowAsync(AppPage.Hotkeys);
        Assert.Equal(200, Page(bench).Sounds.Count);
        Assert.InRange(bench.Window.GetVisualDescendants().OfType<HotkeyBox>().Count(), 4, 40);

        // The Tab key gets to the first one, and still past the last one that has a control.
        var last = bench.Find<ItemsControl>("MixerList").GetVisualDescendants().OfType<Button>().Last(button => button.Name == "SetButton");
        last.Focus();
        Assert.Equal(["Set hotkey for Mute everything, or end that", "Change hotkey for Sound 001"], Reached(RawInputModifiers.None, 2));
        bench.Find<FAItemsRepeater>("SoundList").GetVisualDescendants().OfType<Button>().First(button => button.Name == "SetButton").Focus();
        Assert.Equal(Enumerable.Range(1, 30).Select(i => $"Change hotkey for Sound {i:000}"), Reached(RawInputModifiers.None, 30));
        Assert.Equal(Enumerable.Range(1, 30).Reverse().Select(i => $"Change hotkey for Sound {i:000}"), Reached(RawInputModifiers.Shift, 30));

        // The hotkeys that the keyboard comes to, one after the other.
        List<string> Reached(RawInputModifiers direction, int count)
        {
            var reached = new List<string>();
            for (var i = 0; i < count * 5 && reached.Count < count; i++)
            {
                if ((bench.Window.FocusManager.GetFocusedElement() as Control)?.FindAncestorOfType<HotkeyBox>()?.DataContext is HotkeyBoxViewModel box
                    && box.SetName != reached.LastOrDefault())
                {
                    reached.Add(box.SetName);
                }

                bench.Window.KeyPress(Key.Tab, direction, PhysicalKey.Tab, null);
                bench.Window.KeyRelease(Key.Tab, direction, PhysicalKey.Tab, null);
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }

            return reached;
        }
    }

    [AvaloniaFact]
    public async Task ABoxThatIsScrolledAwayNoLongerWaitsForAKey()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.App.StartAsync();
        var ids = await bench.App.AddSoundsAsync([.. Enumerable.Range(1, 40).Select(i => $"Sound {i:00}")]);
        foreach (var (id, index) in ids.Select((id, index) => (id, index)))
        {
            Set(bench, id, $"{(index < 20 ? "Ctrl" : "Alt")}+F{(index % 20) + 1}");
        }

        await bench.ShowAsync(AppPage.Hotkeys);
        var scroller = bench.Find<FAItemsRepeater>("SoundList").FindAncestorOfType<ScrollViewer>()!;
        Capture(bench, "HearYourselfBox");
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.True(bench.App.Hotkeys.IsCapturing);

        // A little is no reason to end it.
        scroller.Offset += new Vector(0, 40);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.True(bench.App.Hotkeys.IsCapturing);

        scroller.Offset += new Vector(0, 2000);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.False(bench.App.Hotkeys.IsCapturing);
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["hotkeys-set", "hotkeys-capture", "hotkeys-notes", "hotkeys-small"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var bench = new SetupBench(SetupBench.Done);
        await bench.App.StartAsync();
        var ids = await bench.App.AddSoundsAsync("Applause", "Air horn", "Waves on the beach with seagulls and a very distant ship", "Drum roll");
        bench.App.Services.Session.TryEdit(library =>
        {
            library.SetSoundLook(ids[0], "blue", "\U0001F44F", null);
            library.SetSoundLook(ids[2], "teal", "\U0001F30A", null);
        });
        foreach (var (target, chord) in (IEnumerable<(HotkeyTarget, string)>)
        [
            (HotkeyAction.StopAll, "Pause"), (HotkeyAction.MuteMicrophone, "Mouse4"),
            (ids[0], "F6"), (ids[1], "Ctrl+Shift+Alt+PageDown"), (ids[2], "Ctrl+Numpad1"), (ids[3], "K"),
        ])
        {
            Set(bench, target, chord);
        }

        await bench.ShowAsync(AppPage.Hotkeys, PlayerBarTests.Themes.Named(theme));
        if (state == "hotkeys-small")
        {
            (bench.Window.Width, bench.Window.Height) = (640, 480);
        }
        else if (state == "hotkeys-capture")
        {
            bench.Find<HotkeyBox>("StopAllBox").GetVisualDescendants().OfType<Button>().First(button => button.Name == "SetButton").Focus();
            bench.Window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            bench.Window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Assert.True(bench.App.Hotkeys.IsCapturing);
            bench.App.Services.Hotkeys.IsPaused = true;
        }
        else if (state == "hotkeys-notes")
        {
            // One is taken from a sound, one is held by another program, and a game runs as administrator.
            Page(bench).HearYourself.BeginCapture();
            bench.App.Hotkeys.HeldElsewhere.Add(Chord.Parse("F6"));
            bench.App.Hotkeys.Press("K");
            Page(bench).Sounds.Single(row => row.Sound.Id == ids[0]).Hotkey.IsReserved = true;
            bench.App.Hotkeys.Block("game.exe");
        }

        Dispatcher.UIThread.RunJobs();
        using (var picture = TestApp.Capture(bench.Window))
        {
            PlayerBarTests.Themes.Keep(picture, $"{state}-{theme}");
        }

        var scroller = bench.Find<FAItemsRepeater>("SoundList").FindAncestorOfType<ScrollViewer>()!;
        Assert.Equal(scroller.Viewport.Width, scroller.Extent.Width);
        scroller.Offset = new(0, bench.Find<ItemsControl>("MixerList").TransformToVisual((Visual)scroller.Content!)!.Value.M32 - 100);
        Dispatcher.UIThread.RunJobs();
        using (var mixer = TestApp.Capture(bench.Window))
        {
            PlayerBarTests.Themes.Keep(mixer, $"{state}-{theme}-mixer");
        }

        scroller.Offset = new(0, scroller.Extent.Height);
        Dispatcher.UIThread.RunJobs();
        using var below = TestApp.Capture(bench.Window);
        PlayerBarTests.Themes.Keep(below, $"{state}-{theme}-below");
    }

    private static HotkeysPageViewModel Page(SetupBench bench) => (HotkeysPageViewModel)bench.Page;

    private static string[] Names(SetupBench bench) => [.. Page(bench).Sounds.Select(row => row.Sound.Name)];

    private static void Set(SetupBench bench, HotkeyTarget target, string chord)
    {
        Assert.True(bench.App.Services.Hotkeys.Set(target, HotkeySetting.For(Chord.Parse(chord))));
        Dispatcher.UIThread.RunJobs();
    }

    private static HotkeyBox Capture(SetupBench bench, string name)
    {
        var box = bench.Find<HotkeyBox>(name);
        Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(box.FindControl<Button>("SetButton")!)
            .GetProvider<Avalonia.Automation.Provider.IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
        return box;
    }
}
