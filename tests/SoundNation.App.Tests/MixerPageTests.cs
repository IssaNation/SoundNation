using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Tests;

public sealed class MixerPageTests
{
    private static readonly MixerApp Game = FakeMixer.App("eldenring.exe", "Elden Ring", MixerChannel.Game);
    private static readonly MixerApp Chat = FakeMixer.App("discord.exe", "Discord", MixerChannel.Chat);
    private static readonly MixerApp Browser = FakeMixer.App("chrome.exe", "Google Chrome", MixerChannel.Media);
    private static readonly MixerApp Player = FakeMixer.App("spotify.exe", "Spotify", MixerChannel.Media);

    private static readonly AudioDeviceInfo Speakers = new("{0.0.0.00000000}.{speakers}", "Speakers", AudioDeviceDirection.Render, 48000, 2);

    // Strips and rows.
    public static TheoryData<double, double> Layouts => new() { { 1280, 800 }, { 640, 480 } };

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void TheFadersAndMutesReachTheMixer(double width, double height)
    {
        using var app = Create(Game, Chat);
        using var driver = new MixerDriver(app, width, height);

        // With the keyboard, as a screen reader's user has it.
        var fader = driver.In<LevelSlider>("Game", "Fader").GetVisualDescendants().OfType<Slider>().Single();
        Assert.Equal("Game", AutomationProperties.GetName(fader));
        fader.Focus();
        driver.Press(width > 1000 ? Key.Down : Key.Left);
        Assert.Equal(new(99, false), app.Mixer.State[MixerChannel.Game]);

        driver.Click(driver.In<ToggleButton>("Chat", "MuteButton"));
        Assert.Equal(new(100, true), app.Mixer.State[MixerChannel.Chat]);
        Assert.Equal("Muted", AutomationProperties.GetItemStatus(driver.In<LevelSlider>("Chat", "Fader").GetVisualDescendants().OfType<Slider>().Single()));

        // What changes in the mixer is shown.
        app.Mixer.SetChannel(MixerChannel.Game, new(40, true));
        SoundboardDriver.Settle();
        Assert.Equal(0.4, driver.In<LevelSlider>("Game", "Fader").Level);
        Assert.True(driver.In<ToggleButton>("Game", "MuteButton").IsChecked);
    }

    [AvaloniaFact]
    public void TheMicrophoneAndTheSoundsAreThoseOfTheRestOfTheApp()
    {
        using var app = Create();
        using var driver = new MixerDriver(app);

        driver.Click(driver.In<ToggleButton>("Microphone", "MuteButton"));
        driver.In<LevelSlider>("Sounds", "Fader").Level = 0.5;
        Assert.True(app.Services.Audio.Microphone.Muted);
        Assert.Equal(0.5, app.Services.Audio.Sounds.Level);

        app.Services.Audio.SetLevel(EngineChannel.Microphone, 1.5);
        SoundboardDriver.Settle();
        Assert.Equal(1.5, driver.In<LevelSlider>("Microphone", "Fader").Level);
        Assert.False(driver.In<LevelSlider>("Sounds", "Fader").HasMeter);

        // Without a microphone there is nothing to mute.
        app.Services.Audio.SetMicrophoneOn(false);
        SoundboardDriver.Settle();
        Assert.False(driver.In<ToggleButton>("Microphone", "MuteButton").IsEffectivelyEnabled);
        Assert.Equal("Your microphone is turned off.", driver.Page.Own[0].Note);

        driver.Click(driver.In<Button>("Microphone", "LinkButton"));
        Assert.IsType<MicrophonePageViewModel>(((MainWindowViewModel)driver.Window.DataContext!).CurrentPage);
    }

    [AvaloniaFact]
    public void TheBalanceSaysWhatItDoesAndGoesBackToTheMiddle()
    {
        using var app = Create(Game, Chat);
        using var driver = new MixerDriver(app);
        var slider = driver.Find<Slider>("BalanceSlider");
        var reset = driver.Find<Button>("ResetBalanceButton");
        Assert.False(reset.IsEffectivelyEnabled);

        slider.Focus();
        driver.Press(Key.Right);
        Assert.Equal(5, app.Mixer.State.Balance);
        Assert.Equal("The game is 5% quieter", AutomationProperties.GetItemStatus(slider));

        driver.Press(Key.Home);
        Assert.Equal(-100, app.Mixer.State.Balance);
        Assert.Equal("You hear only the game", driver.Page.BalanceText);

        driver.Click(reset);
        Assert.Equal(0, app.Mixer.State.Balance);
        Assert.Null(driver.Page.BalanceText);
    }

    [AvaloniaFact]
    public void MutingEverythingCanBeSeenEverywhereAndKeepsTheFaders()
    {
        using var app = Create(Game);
        app.Mixer.SetChannel(MixerChannel.Game, new(40, false));
        app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        using var driver = new MixerDriver(app);

        driver.Click(driver.Find<ToggleButton>("MuteAllButton"));

        Assert.True(app.Mixer.State.IsAllMuted);
        Assert.True(driver.Find<Border>("AllMutedStrip").IsEffectivelyVisible);
        var text = driver.Find<TextBlock>("AllMutedText");
        Assert.Contains("your microphone stays muted", text.Text, StringComparison.Ordinal);

        // It never says more than what is true.
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        app.Mixer.SetLeftAlone(Game.Key, true);
        SoundboardDriver.Settle();
        Assert.Equal("Your apps and your sounds are muted. Your microphone is on. Some apps are not muted: SoundNation leaves them alone, or they were unmuted elsewhere.", text.Text);
        app.Mixer.State = app.Mixer.State with { Apps = [Game with { Sessions = [new("Headphones", MixLevel.Neutral, IsOutside: true, IsActive: true)] }] };
        SoundboardDriver.Settle();
        Assert.Contains("unmuted elsewhere", text.Text, StringComparison.Ordinal);
        app.Mixer.State = app.Mixer.State with { Problem = MixerProblem.NoAccess };
        SoundboardDriver.Settle();
        Assert.Equal("Your sounds are muted, but your apps are not: SoundNation cannot change them now. Your microphone is on.", text.Text);
        app.Mixer.State = app.Mixer.State with { Problem = MixerProblem.None };
        SoundboardDriver.Settle();
        Assert.All(["Game", "Chat", "Media", "Other", "Sounds"], strip => Assert.True(driver.In<LevelSlider>(strip, "Fader").IsMuted));

        // The mutes of the strips are their own.
        Assert.False(driver.In<ToggleButton>("Game", "MuteButton").IsChecked);

        driver.Click(driver.Find<ToggleButton>("MuteAllButton"));
        Assert.False(app.Mixer.State.IsAllMuted);
        Assert.False(driver.Find<Border>("AllMutedStrip").IsEffectivelyVisible);
        Assert.Equal(40, app.Mixer.State[MixerChannel.Game].Percent);
    }

    [AvaloniaTheory]
    [InlineData(MixerProblem.NoAccess, "Windows does not let SoundNation")]
    [InlineData(MixerProblem.NoJournal, "SoundNation cannot save")]
    public void AProblemIsExplainedAndOnlyWhatStillWorksCanBeUsed(MixerProblem problem, string text)
    {
        using var app = Create();
        app.Mixer.State = new() { Problem = problem };
        using var driver = new MixerDriver(app);

        Assert.StartsWith(text, driver.Find<TextBlock>("ProblemText").Text, StringComparison.Ordinal);
        Assert.False(driver.In<LevelSlider>("Game", "Fader").IsEffectivelyEnabled);
        Assert.False(driver.In<ToggleButton>("Game", "MuteButton").IsEffectivelyEnabled);
        Assert.False(driver.Find<Slider>("BalanceSlider").IsEffectivelyEnabled);
        Assert.True(driver.In<LevelSlider>("Microphone", "Fader").IsEffectivelyEnabled);
        Assert.True(driver.In<LevelSlider>("Sounds", "Fader").IsEffectivelyEnabled);

        app.Mixer.State = new();
        SoundboardDriver.Settle();
        Assert.False(driver.Find<Border>("ProblemStrip").IsEffectivelyVisible);
        Assert.True(driver.In<LevelSlider>("Game", "Fader").IsEffectivelyEnabled);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void AnAppMovesWithTheKeyboardAndKeepsTheFocus(double width, double height)
    {
        using var app = Create(Game, Chat, Player);
        using var driver = new MixerDriver(app, width, height);
        driver.AppButton("Elden Ring").Focus(NavigationMethod.Tab);
        driver.Press(Key.Enter);

        var chat = driver.Find<UniformGrid>("ChannelButtons").Children.OfType<ToggleButton>().ToList();
        Assert.Equal([true, false, false, false], chat.Select(button => button.IsChecked == true));
        chat[(int)MixerChannel.Media].Focus(NavigationMethod.Tab);
        driver.Press(Key.Space);
        Settle(driver);

        Assert.Equal(["Elden Ring", "Spotify"], driver.AppsIn("Media"));
        Assert.Empty(driver.AppsIn("Game"));
        Assert.Same(driver.AppButton("Elden Ring"), driver.Focused);
        Assert.DoesNotContain(driver.Window.GetVisualDescendants(), visual => visual is MixerAppCard);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void AnAppCanBeDraggedIntoAnotherChannel(double width, double height)
    {
        using var app = Create(Game, Chat);
        using var driver = new MixerDriver(app, width, height);

        var point = driver.Drag("Elden Ring", MixerChannel.Chat);
        Assert.Equal([false, true, false, false], driver.Page.Channels.Select(strip => strip.IsDropTarget));
        driver.Drop(point);

        Assert.Equal(["Discord", "Elden Ring"], driver.AppsIn("Chat"));
        Assert.DoesNotContain(driver.Page.Channels, strip => strip.IsDropTarget);
        Assert.Empty(driver.Find<Canvas>("DragLayer").Children);
        Assert.DoesNotContain(driver.Window.GetVisualDescendants(), visual => visual is MixerAppCard);
    }

    [AvaloniaFact]
    public void AnAppThatIsDroppedElsewhereStaysWhereItIs()
    {
        using var app = Create(Game, Chat);
        using var driver = new MixerDriver(app);

        driver.Drag("Elden Ring", MixerChannel.Chat);
        driver.Drop(driver.PointOn(driver.Strip("Sounds")));

        Assert.Equal(["Elden Ring"], driver.AppsIn("Game"));
        Assert.Empty(driver.Find<Canvas>("DragLayer").Children);
    }

    [AvaloniaFact]
    public void AnAppHasItsOwnLevelAndMuteAndCanBeLeftAlone()
    {
        using var app = Create(Game);
        using var driver = new MixerDriver(app);
        Assert.Null(AutomationProperties.GetItemStatus(driver.AppButton("Elden Ring")));
        driver.Open("Elden Ring");

        driver.Find<LevelSlider>("AppLevel").Level = 0.4;
        Assert.Equal(new(40, false), app.Mixer.State.Apps[0].Mix);
        Assert.Equal("Its own level is 40%.", AutomationProperties.GetItemStatus(driver.AppButton("Elden Ring")));

        driver.Click(driver.Find<ToggleButton>("AppMute"));
        Assert.Equal(new(40, true), app.Mixer.State.Apps[0].Mix);
        Assert.Equal("Muted.", AutomationProperties.GetItemStatus(driver.AppButton("Elden Ring")));

        driver.Click(driver.Find<ToggleSwitch>("LeaveAloneSwitch"));
        Assert.True(app.Mixer.State.Apps[0].IsLeftAlone);
        Assert.Equal("SoundNation leaves it alone.", AutomationProperties.GetItemStatus(driver.AppButton("Elden Ring")));
        Assert.False(driver.Find<LevelSlider>("AppLevel").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void AnAppThatEndsWhileItIsOpenClosesItsFlyout()
    {
        using var app = Create(Game, Chat);
        using var driver = new MixerDriver(app);
        driver.Open("Elden Ring");

        app.Mixer.State = app.Mixer.State with { Apps = [Chat] };
        SoundboardDriver.Settle();

        Assert.DoesNotContain(driver.Window.GetVisualDescendants(), visual => visual is MixerAppCard);
        Assert.Empty(driver.AppsIn("Game"));
    }

    [AvaloniaFact]
    public void OnlyABrowserSaysThatAllItsTabsAreOneApp()
    {
        using var app = Create(Game, Browser);
        using var driver = new MixerDriver(app);

        driver.Open("Google Chrome");
        Assert.True(driver.Find<TextBlock>("BrowserText").IsEffectivelyVisible);
        driver.Press(Key.Escape);
        driver.Open("Elden Ring");
        Assert.False(driver.Find<TextBlock>("BrowserText").IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(80, false, false, 100, false, "Headphones: 80%")]
    [InlineData(10, false, false, 12, false, "Headphones: 10%, because it was at 12% before SoundNation")]
    [InlineData(80, false, true, 100, false, "Headphones: 80%. This was changed outside SoundNation, so it stays until you move something here.")]
    [InlineData(80, true, false, 100, false, "Headphones: muted")]
    [InlineData(80, true, false, 100, true, "Headphones: muted, because it was muted before SoundNation")]
    [InlineData(80, true, true, 100, false, "Headphones: muted. This was done outside SoundNation, so it stays until you move something here.")]
    public void WhatWindowsHasIsExplained(int percent, bool isMuted, bool isOutside, int before, bool wasMuted, string expected)
    {
        using var app = Create();
        app.Mixer.State = app.Mixer.State with
        {
            Channels = app.Mixer.State.Channels.SetItem(0, new(80, false)),
            Apps = [Game with { Sessions = [new("Headphones", new(percent, isMuted), isOutside, IsActive: true)] }],
            Changes = [new("Elden Ring", "Headphones", new(before, wasMuted), new(percent, isMuted))],
        };
        using var driver = new MixerDriver(app);

        var shown = driver.Page.Channels[0].Apps[0];

        Assert.Equal(expected, shown.WindowsText);
        Assert.Equal(isOutside, shown.IsOutside);
    }

    [AvaloniaTheory]
    [InlineData(8, "Headphones: 8%, because it was at 50% before SoundNation")]
    [InlineData(14, "Headphones: 14%")]
    public void AlsoAtALowLevelItIsExplainedWhyAnAppIsQuieter(int percent, string expected)
    {
        using var app = Create();
        app.Mixer.State = app.Mixer.State with
        {
            Channels = app.Mixer.State.Channels.SetItem(0, new(15, false)),
            Apps = [Game with { Sessions = [new("Headphones", new(percent, false), IsOutside: false, IsActive: true)] }],
            Changes = [new("Elden Ring", "Headphones", new(50, false), new(percent, false))],
        };
        using var driver = new MixerDriver(app);

        Assert.Equal(expected, driver.Page.Channels[0].Apps[0].WindowsText);
    }

    [AvaloniaFact]
    public async Task WhatWasChangedIsListedAndCanBePutBackAfterAQuestion()
    {
        using var app = Create(Game);
        app.Mixer.SetChannel(MixerChannel.Game, new(80, false));
        app.Mixer.State = app.Mixer.State with { Changes = [new("Elden Ring", "Headphones", new(100, false), new(80, false)), new("Zoom", "Speakers", new(100, true), null) { DeviceId = "{speakers}" }] };
        app.Services.DeviceNames.Set("{speakers}", "Desk");
        using var driver = new MixerDriver(app);
        List<string> rows = [];
        app.Dialogs.OnShow = dialog =>
        {
            rows.AddRange(((MixerChanges)dialog.Content!).FindControl<ListBox>("ChangeList")!.ItemsSource!.Cast<MixerChangeRow>().Select(row => row.Text));
            return FAContentDialogResult.Primary;
        };

        // The question is answered with no.
        await driver.Page.ShowChangesCommand.ExecuteAsync(null);
        Assert.Equal(["Elden Ring on Headphones. Before: 100%. Now: 80%.", "Zoom on Desk. Before: Muted. Now: Not running."], rows);
        Assert.Equal(["What SoundNation changed", "Restore Windows audio?"], app.Dialogs.Shown);
        Assert.Equal(80, app.Mixer.State[MixerChannel.Game].Percent);
        Assert.Null(app.Services.Notices.Text);

        app.Dialogs.Confirms = true;
        await driver.Page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(100, app.Mixer.State[MixerChannel.Game].Percent);
        Assert.Equal("Your apps have the volume and the device again that they had before SoundNation.", app.Services.Notices.Text);

        app.Mixer.CanRestore = false;
        await driver.Page.RestoreCommand.ExecuteAsync(null);
        Assert.StartsWith("Not everything could be put back.", app.Services.Notices.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void TheMenuOpensTheMixerOfWindows()
    {
        using var app = Create();
        using var driver = new MixerDriver(app);

        driver.Click(driver.Find<Button>("MoreButton"));
        driver.Click(driver.Window.GetVisualDescendants().OfType<MenuItem>().Last());

        Assert.Equal([new Uri("ms-settings:apps-volume")], app.Dialogs.Opened);
    }

    [AvaloniaFact]
    public void TheMetersMoveOnlyWhileSomebodySeesThem()
    {
        using var app = Create(Game, Browser, Player);
        using var driver = new MixerDriver(app);
        Assert.Equal(1, app.Mixer.Watchers);

        app.Mixer.ShowMeters((Game.Key, 0.5f), (Browser.Key, 0.25f), (Player.Key, 0.125f));
        Assert.Equal([0.5, 0, 0.25, 0], driver.Page.Channels.Select(strip => strip.Peak));
        Assert.Equal([0.25, 0.125], driver.Page.Channels[(int)MixerChannel.Media].Apps.Select(shown => shown.Peak));

        // One that goes on although its channel is muted, such as an app that is left alone, is seen.
        app.Mixer.SetChannel(MixerChannel.Media, new(100, true));
        app.Mixer.ShowMeters((Browser.Key, 0.25f));
        SoundboardDriver.Settle();
        Assert.Equal(0.25, driver.In<LevelSlider>("Media", "Fader").MeterPeak);

        app.Services.Poll.IsWindowVisible = false;
        Assert.Equal(0, app.Mixer.Watchers);
        Assert.All(driver.Page.Channels, strip => Assert.Equal(0, strip.Peak));
        app.Services.Poll.IsWindowVisible = true;
        Assert.Equal(1, app.Mixer.Watchers);

        app.Services.NavigateTo(AppPage.Soundboard);
        Assert.Equal(0, app.Mixer.Watchers);
        app.Services.Poll.IsWindowVisible = false;
        app.Services.Poll.IsWindowVisible = true;
        Assert.Equal(0, app.Mixer.Watchers);
    }

    [AvaloniaFact]
    public void AScreenReaderHearsNoMeters()
    {
        using var app = Create(Game);
        using var driver = new MixerDriver(app);

        // Everything it can reach, with what it says.
        string[] Read() =>
        [
            .. driver.View.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
                .Select(ControlAutomationPeer.CreatePeerForElement).Where(peer => peer.IsControlElement())
                .Select(peer => $"{peer.GetName()} {peer.GetItemStatus()} {peer.GetProvider<IRangeValueProvider>()?.Value}"),
        ];
        var before = Read();
        Assert.Contains("Elden Ring  ", before);

        app.Mixer.ShowMeters((Game.Key, 0.5f));
        SoundboardDriver.Settle();

        Assert.Equal(before, Read());
    }

    [AvaloniaFact]
    public void TheAppsStayTheSameControlsWhileOthersComeAndGo()
    {
        using var app = Create(Browser, Player);
        using var driver = new MixerDriver(app);
        var button = driver.AppButton("Spotify");
        button.Focus();

        app.Mixer.State = app.Mixer.State with { Apps = [Game, FakeMixer.App("itunes.exe", "iTunes", MixerChannel.Media), Player] };
        SoundboardDriver.Settle();

        Assert.Equal(["iTunes", "Spotify"], driver.AppsIn("Media"));
        Assert.Same(button, driver.Focused);
    }

    [AvaloniaFact]
    public void ThereAreStripsOnlyWithRoomForThem()
    {
        using var app = Create(Game);
        using var driver = new MixerDriver(app);
        bool HasRows() => driver.View.GetVisualDescendants().OfType<ScrollViewer>().Any(scroller => scroller.Name == "RowScroller");

        foreach (var (width, height, hasRows) in new[] { (1280, 800, false), (1920, 700, false), (1000, 800, true), (1280, 520, true), (640, 480, true), (1280, 800, false) })
        {
            (driver.Window.Width, driver.Window.Height) = (width, height);
            Settle(driver);

            Assert.Equal(hasRows, HasRows());
            Assert.Equal(["Elden Ring"], driver.AppsIn("Game"));
        }
    }

    [AvaloniaFact]
    public void TheWindowOpensOnTheMixerIfThatWasShownLast()
    {
        using var app = Create();
        using (var driver = new MixerDriver(app))
        {
            // The other pages do not count.
            app.Services.NavigateTo(AppPage.Settings);
        }

        Assert.Equal(AppPage.Mixer, new MainWindowViewModel(app.Services).Page);

        var model = new MainWindowViewModel(app.Services);
        model.NavigateTo(AppPage.Soundboard);
        Assert.Equal(AppPage.Soundboard, new MainWindowViewModel(app.Services).Page);
    }

    [AvaloniaFact]
    public async Task ADeviceIsChosenInTheCard()
    {
        using var app = Create(Game with { Sessions = [new("Headphones", new(100, false), IsOutside: false, IsActive: true) { DeviceId = TestApp.Headphones.Id }] });
        app.Catalog.Devices = [.. app.Catalog.Devices, Speakers];
        app.Services.DeviceNames.Set(TestApp.Headphones.Id, "My headset");
        using var driver = new MixerDriver(app);
        driver.Open("Elden Ring");
        Assert.Equal(["eldenring.exe"], app.Mixer.Looks);

        // What others hear is no place for an app.
        var box = driver.Find<ComboBox>("DeviceBox");
        Assert.Equal(["Windows' default (My headset)", "My headset", "Speakers"], Lines());
        Assert.Equal(("Windows' default (My headset)", "My headset: 100%"), (box.SelectedItem?.ToString(), driver.Find<TextBlock>("WindowsText").Text));

        box.SelectedIndex = 2;
        SoundboardDriver.Settle();
        Assert.Equal(Speakers.Id, app.Mixer.State.Apps[0].Device?.Id);
        Assert.False(driver.Find<TextBlock>("DeviceNote").IsVisible);

        // It is unplugged, and still what Windows has for the app.
        app.Catalog.Devices = [TestApp.Headphones];
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => box.ItemCount == 3 && box.SelectedItem is DeviceChoice { IsMissing: true });
        Assert.Equal($"{Speakers.Id} (not connected)", box.SelectedItem?.ToString());
        Assert.Equal(Speakers.Id, app.Mixer.State.Apps[0].Device?.Id);

        // Somebody chose it in Windows, where also the other end of a cable can be chosen.
        app.Catalog.Devices = [TestApp.Headphones, TestApp.Cable];
        app.Catalog.RaiseDevicesChanged();
        app.Mixer.SetDevice("eldenring.exe", TestApp.Cable.Id);
        await TestApp.WaitUntilAsync(() => box.SelectedItem?.ToString() == TestApp.Cable.Id);

        box.SelectedIndex = 0;
        SoundboardDriver.Settle();
        Assert.Equal(new(MixerDeviceKind.Default), app.Mixer.State.Apps[0].Device! with { Name = null });

        driver.Click(driver.Find<ToggleSwitch>("LeaveAloneSwitch"));
        Assert.False(box.IsEffectivelyEnabled);

        string[] Lines() => [.. box.Items.Select(line => line!.ToString()!)];
    }

    [AvaloniaTheory]
    [InlineData(MixerDeviceProblem.NotConnected, "This device is not connected any more.")]
    [InlineData(MixerDeviceProblem.ForOthers, "Others hear what plays on this device, so SoundNation sends no app there.")]
    [InlineData(MixerDeviceProblem.Refused, "Windows did not take this. Try again, or choose the device in Windows' volume mixer.")]
    [InlineData(MixerDeviceProblem.NoJournal, "SoundNation could not write down which device Elden Ring had before, so it changed nothing.")]
    public void ADeviceThatIsNotTakenIsToldAbout(MixerDeviceProblem problem, string expected)
    {
        using var app = Create(Game);
        app.Mixer.DeviceProblem = problem;
        using var driver = new MixerDriver(app);
        driver.Open("Elden Ring");
        var box = driver.Find<ComboBox>("DeviceBox");
        box.SelectedIndex = 1;
        SoundboardDriver.Settle();

        // The list shows what Windows has.
        Assert.Equal((0, expected), (box.SelectedIndex, driver.Find<TextBlock>("DeviceNote").Text));
    }

    [AvaloniaFact]
    public void TheCardOfADroppedAppSaysWhatWentWrong()
    {
        using var app = Create(Game);
        app.Catalog.Devices = [.. app.Catalog.Devices, Speakers];
        app.Mixer.DeviceProblem = MixerDeviceProblem.NotConnected;
        using var driver = new MixerDriver(app);
        driver.Drag("Elden Ring", MixerChannel.Other);
        var target = driver.Find<Border>("DeviceBar").GetVisualDescendants().OfType<Border>()
            .Single(border => border.DataContext is MixerDropDevice { Name: "Speakers" } && border.Classes.Contains("DropDevice"));
        driver.Drop(driver.PointOn(target));
        Assert.Equal("This device is not connected any more.", driver.Find<TextBlock>("DeviceNote").Text);

        // It is told about once.
        driver.Press(Key.Escape);
        driver.Open("Elden Ring");
        Assert.False(driver.Find<TextBlock>("DeviceNote").IsVisible);
    }

    [AvaloniaFact]
    public void TheKeyboardStaysInTheCardWhenTheListOfDevicesCloses()
    {
        using var app = Create(Game);
        using var driver = new MixerDriver(app);
        driver.Open("Elden Ring");
        var box = driver.Find<ComboBox>("DeviceBox");
        box.Focus();
        driver.Press(Key.F4);
        Assert.True(box.IsDropDownOpen);

        driver.Press(Key.Escape);
        Assert.False(box.IsDropDownOpen);
        Assert.Same(box, driver.Focused);

        driver.Press(Key.Escape);
        Assert.Same(driver.AppButton("Elden Ring"), driver.Focused);
    }

    [AvaloniaFact]
    public void WhatWindowsHasIsShownAlsoWhenItIsNoSingleDevice()
    {
        using var app = Create(Game with { Device = new(MixerDeviceKind.Mixed) }, Player with { Device = new(MixerDeviceKind.Unknown) }, Chat with { Device = null });
        using var driver = new MixerDriver(app);
        var (game, chat, player) = (driver.Page.Channels[0].Apps[0], driver.Page.Channels[1].Apps[0], driver.Page.Channels[2].Apps[0]);
        Assert.Equal((null, "Several devices", true), (game.Device, game.DevicePlaceholder, game.HasDevices));
        Assert.Equal((null, "Windows does not say", true), (player.Device, player.DevicePlaceholder, player.HasDevices));
        Assert.Equal((false, false), (chat.HasDevices, chat.IsDeviceMissing));

        app.Mixer.State = app.Mixer.State with { Apps = [Game with { StillOn = Game.Sessions[0] }] };
        Assert.Equal("Elden Ring still plays on Headphones. Restart it, or choose the device in its own settings.", game.DeviceNote);

        // A restart does not help while that device is not connected.
        app.Mixer.State = app.Mixer.State with { Apps = [Game with { Device = new(MixerDeviceKind.Chosen, "{gone}", "Television"), StillOn = Game.Sessions[0] }] };
        Assert.Equal((true, null), (game.Device?.IsMissing, game.DeviceNote));
    }

    [AvaloniaFact]
    public void WithoutThatPartOfWindowsTheCardLeadsToWindows()
    {
        using var app = Create(Game);
        app.Mixer.State = app.Mixer.State with { CanChooseDevice = false, Apps = [app.Mixer.State.Apps[0] with { Device = null }] };
        using var driver = new MixerDriver(app);
        driver.Open("Elden Ring");
        Assert.False(driver.Find<ComboBox>("DeviceBox").IsEffectivelyVisible);
        driver.Click(driver.Find<Button>("WindowsMixerButton"));
        Assert.Equal("ms-settings:apps-volume", Assert.Single(app.Dialogs.Opened).OriginalString);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void AnAppCanBeDraggedOnADevice(double width, double height)
    {
        using var app = Create(Game, Chat with { Device = null });
        app.Catalog.Devices = [.. app.Catalog.Devices, Speakers];
        using var driver = new MixerDriver(app, width, height);
        var bar = driver.Find<Border>("DeviceBar");
        Assert.False(bar.IsVisible);

        // It has none of its own.
        driver.Drag("Discord", MixerChannel.Media);
        Assert.False(bar.IsVisible);
        driver.Drop(new(5, 5));

        driver.Drag("Elden Ring", MixerChannel.Other);
        Assert.Equal(["Headphones", "Speakers"], driver.Page.DropDevices.Select(device => device.Name));
        var target = bar.GetVisualDescendants().OfType<Border>().Single(border => border.DataContext is MixerDropDevice { Name: "Speakers" } && border.Classes.Contains("DropDevice"));
        var point = driver.PointOn(target);
        driver.Window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Assert.Equal([false, true], driver.Page.DropDevices.Select(device => device.IsDropTarget));
        Assert.DoesNotContain(driver.Page.Channels, strip => strip.IsDropTarget);

        // Beside the devices nothing below the bar is meant.
        driver.Window.MouseMove(bar.TranslatePoint(new(bar.Bounds.Width - 4, 4), driver.Window)!.Value, RawInputModifiers.LeftMouseButton);
        Assert.DoesNotContain(driver.Page.Channels, strip => strip.IsDropTarget);
        driver.Drop(point);

        Assert.Equal(Speakers.Id, app.Mixer.State.Apps.Single(shown => shown.Name == "Elden Ring").Device?.Id);
        Assert.Equal(["Elden Ring"], driver.AppsIn("Game"));
        Assert.False(bar.IsVisible);
        Assert.Equal("Speakers", driver.Find<ComboBox>("DeviceBox").SelectedItem?.ToString());
    }

    [AvaloniaFact]
    public async Task ChangedDevicesAreListedAndCanBeKept()
    {
        using var app = Create(Game);
        var windowsDefault = new MixerDevice(MixerDeviceKind.Default);
        app.Services.DeviceNames.Set(TestApp.Headphones.Id, "My headset");
        app.Mixer.State = app.Mixer.State with
        {
            DeviceChanges =
            [
                new("a", "Discord", new(MixerDeviceKind.Chosen, TestApp.Headphones.Id, "Headphones"), windowsDefault, IsRunning: true, IsToPutBack: false),
                new("b", "Spotify", new(MixerDeviceKind.Chosen, "gone"), new(MixerDeviceKind.Mixed), IsRunning: false, IsToPutBack: false),
                new("c", "Steam", new(MixerDeviceKind.Chosen, "gone"), windowsDefault, IsRunning: false, IsToPutBack: true),
                new("d", "Zoom", windowsDefault, new(MixerDeviceKind.Chosen, "tv", "Television"), IsRunning: true, IsToPutBack: true),
            ],
        };
        using var driver = new MixerDriver(app);
        await app.Services.Devices.Load();
        app.Dialogs.Window = driver.Window;
        driver.Page.ShowChangesCommand.Execute(null);
        await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(driver.Window) is { IsLoaded: true });
        Assert.Contains(null, app.Mixer.Looks);
        Assert.Equal(
            [
                "Discord: Plays on My headset. Before: Windows' default.",
                "Spotify: Plays on Unknown device. Before: Several devices.",
                "Steam: Gets its old device back when it next plays: Windows' default.",
                "Zoom: Gets its old device back as soon as that is connected: Television.",
            ],
            Rows());
        Assert.False(driver.Find<StackPanel>("Table").IsVisible);

        // What cannot be written down stays in the list.
        app.Mixer.CanKeep = false;
        Press("Let Steam keep the device it has now");
        Assert.Equal(4, Rows().Count());
        var note = driver.Find<TextBlock>("NotKeptText");
        Assert.Equal((true, "SoundNation could not save this, so nothing has changed for Steam. Try again later."), (note.IsEffectivelyVisible, note.Text));
        Assert.Equal("Let Steam keep the device it has now", AutomationProperties.GetName(driver.Focused!));
        app.Mixer.CanKeep = true;

        Press("Let Discord keep the device it has now");
        Assert.Equal(["b", "c", "d"], app.Mixer.State.DeviceChanges.Select(change => change.Program));
        Assert.Equal("Let Spotify keep the device it has now", AutomationProperties.GetName(driver.Focused!));
        Assert.False(note.IsVisible);

        Press("Let Spotify keep the device it has now");
        Press("Let Steam keep the device it has now");
        Press("Let Zoom keep the device it has now");
        Assert.True(driver.Find<TextBlock>("NoneText").IsVisible);
        Assert.Equal("Close", (driver.Focused as Button)?.Content);
        driver.Press(Key.Escape);

        IEnumerable<string> Rows() => driver.Find<ItemsControl>("DeviceList").ItemsSource!.Cast<MixerDeviceRow>().Select(row => $"{row.App}: {row.Text}");

        void Press(string name)
        {
            driver.Window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name).Focus(NavigationMethod.Tab);
            driver.Press(Key.Space);
        }
    }

    [AvaloniaFact]
    public async Task ThatADeviceIsNotKeptIsSaidAlsoAfterTheDialog()
    {
        using var app = Create(Game);
        app.Mixer.State = app.Mixer.State with
        {
            DeviceChanges = [new("a", "Zoom", new(MixerDeviceKind.Chosen, "tv", "Television"), new(MixerDeviceKind.Default), IsRunning: false, IsToPutBack: true)],
        };
        using var driver = new MixerDriver(app);
        app.Dialogs.Window = driver.Window;
        var shown = driver.Page.ShowChangesCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(driver.Window) is { IsLoaded: true });
        (app.Mixer.CanKeep, app.Mixer.HoldKeep) = (false, new());
        driver.Window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Let Zoom keep the device it has now").Focus(NavigationMethod.Tab);
        driver.Press(Key.Space);
        driver.Press(Key.Escape);
        await shown;
        Assert.Null(app.Services.Notices.Text);

        app.Mixer.HoldKeep.SetResult();
        await TestApp.WaitUntilAsync(() => app.Services.Notices.Text is not null);
        Assert.Equal("SoundNation could not save this, so nothing has changed for Zoom. Try again later.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task WhatGoesBackLaterIsSaidBeforeAndAfter()
    {
        using var app = Create(Game);
        app.Mixer.CanRestore = false;
        app.Mixer.State = app.Mixer.State with
        {
            DeviceChanges = [new("a", "Zoom", new(MixerDeviceKind.Chosen, "tv", "Television"), new(MixerDeviceKind.Default), IsRunning: false, IsToPutBack: false)],
        };
        using var driver = new MixerDriver(app);
        Assert.EndsWith("An app that has no sound now gets its device back when it next plays.", driver.Page.RestoreText, StringComparison.Ordinal);
        app.Dialogs.Confirms = true;
        await driver.Page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal("Some apps get their device back later. \"What SoundNation changed\" shows which ones.", app.Services.Notices.Text);

        // A promise that is not on the disk may not be kept.
        app.Mixer.State = app.Mixer.State with { AreDeviceNotesSaved = false };
        await driver.Page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(
            "SoundNation could not save which apps still get their device back, so it may forget that when it closes. Some apps get their device back later. \"What SoundNation changed\" shows which ones.",
            app.Services.Notices.Text);
    }

    private static TestApp Create(params MixerApp[] apps)
    {
        var app = new TestApp();
        app.Mixer.State = app.Mixer.State with { Apps = [.. apps.OrderBy(shown => shown.Name, StringComparer.Ordinal)] };
        return app;
    }

    // What is posted for after a flyout, too.
    private static void Settle(MixerDriver driver)
    {
        driver.Window.UpdateLayout();
        SoundboardDriver.Settle();
        SoundboardDriver.Settle();
    }
}
