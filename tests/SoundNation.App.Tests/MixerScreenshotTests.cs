using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws the mixer in each theme and size. To keep the pictures, set <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class MixerScreenshotTests
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    // Programs that every Windows has, for icons that differ.
    private static readonly string[] Programs =
        ["explorer.exe", "notepad.exe", "regedit.exe", @"System32\dxdiag.exe", @"System32\cmd.exe", @"System32\charmap.exe", @"System32\taskmgr.exe", @"System32\msinfo32.exe", @"System32\mmc.exe"];

    public static TheoryData<string, string> StatesAndThemes => new MatrixTheoryData<string, string>(
        ["none", "profile", "game", "few", "many", "muted", "marks", "problem", "card", "device", "devices", "no device", "browser", "changes", "not kept", "no changes", "restore", "menu", "drag"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task TheMixerCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp();
        await app.StartAsync();
        Prepare(app, state);
        var window = app.ShowWindow(PlayerBarTests.Themes.Named(theme));
        app.Services.NavigateTo(AppPage.Mixer);
        foreach (var (width, height) in SizesFor(state, theme))
        {
            (window.Width, window.Height) = (width, height);
            SoundboardDriver.Settle();
            await TestApp.WaitUntilAsync(() => Page(window).Channels.SelectMany(strip => strip.Apps).All(shown => shown.App.ExecutablePath is null || shown.Icon is not null));
            await OpenAsync(app, window, state);
            app.Mixer.ShowMeters([.. app.Mixer.State.Apps.Select((shown, index) => (shown.Key, shown.IsActive && !(shown.Mix.IsMuted || app.Mixer.State.IsAllMuted || app.Mixer.State[shown.Channel].IsMuted) ? 0.9f / (1 + (index % 5 * 4)) : 0))]);
            app.Engine.Meters.Microphone.Update(0.2f, 480);
            app.Services.Poll.Tick();

            using var picture = TestApp.Capture(window);

            Assert.Equal(width, picture.PixelSize.Width);
            PlayerBarTests.Themes.Keep(picture, $"mixer-{state.Replace(' ', '-')}-{theme}-{width}");
            await CloseAsync(app, window, state);
        }

        window.Close();
    }

    // The pseudo language looks at both sizes by itself, except with something open.
    private static (int Width, int Height)[] SizesFor(string state, string theme) => (state, theme) switch
    {
        ("few" or "many" or "profile" or "game", not PseudoLanguage.Theme) => [(1280, 800), (1920, 1080), (900, 620), (640, 480)],
        ("none" or "profile" or "game" or "few" or "many" or "muted" or "marks" or "problem", PseudoLanguage.Theme) => [(1280, 800)],
        _ => [(1280, 800), (640, 480)],
    };

    private static MixerPageViewModel Page(MainWindow window) => (MixerPageViewModel)((MainWindowViewModel)window.DataContext!).CurrentPage;

    private static MixerApp App(int program, string key, string name, MixerChannel channel, int percent = 100, bool isMuted = false, bool isActive = true, bool isOutside = false) =>
        FakeMixer.App(key, name, channel, percent, isMuted, isActive, isOutside) with { ExecutablePath = program < 0 ? null : Path.Combine(Windows, Programs[program % Programs.Length]) };

    private static void Prepare(TestApp app, string state)
    {
        if (state is "none")
        {
            return;
        }

        app.Catalog.Devices =
        [
            .. app.Catalog.Devices,
            new("{speakers}", "Speakers (Realtek(R) Audio)", AudioDeviceDirection.Render, 48000, 2),
            new("{monitor}", "27-inch monitor with a long name (NVIDIA High Definition Audio)", AudioDeviceDirection.Render, 48000, 2),
        ];
        ImmutableArray<MixerApp> apps =
        [
            App(0, "chrome.exe", "Google Chrome", MixerChannel.Media, percent: 60),
            App(1, "discord.exe", "Discord", MixerChannel.Chat),
            App(2, "eldenring.exe", "Elden Ring", MixerChannel.Game),
            App(3, "spotify.exe", "Spotify", MixerChannel.Media),
            App(4, "steam.exe", "Steam", MixerChannel.Other, isActive: false),
            App(-1, MixerApp.SystemSoundsKey, "System sounds", MixerChannel.Other, isActive: false),
        ];
        app.Mixer.State = new()
        {
            Apps = apps,
            Channels = [new(80, false), new(100, false), new(45, false), new(70, false)],
            Balance = state == "few" ? 0 : 30,
            CanChooseDevice = true,
            Changes =
            [
                new("Elden Ring", "Headphones", new(100, false), new(80, false)),
                new("Google Chrome", "Headphones", new(100, false), new(27, false)),
                new("Spotify", "Speakers", new(12, false), new(5, false)),
                new("Zoom", "Headphones", new(100, false), null),
                new("Steam", "Headphones", new(100, false), new(70, true)),
            ],
            DeviceChanges =
            [
                new("a", "Elden Ring", new(MixerDeviceKind.Chosen, "{speakers}", "Speakers (Realtek(R) Audio)"), new(MixerDeviceKind.Default), IsRunning: true, IsToPutBack: false),
                new("b", "Zoom", new(MixerDeviceKind.Default), new(MixerDeviceKind.Chosen, "{tv}", "Television"), IsRunning: true, IsToPutBack: true),
            ],
        };
        switch (state)
        {
            case "profile" or "game":
                var profile = app.Services.Profiles.Create("Elden Ring", "eldenring.exe");
                if (state == "game")
                {
                    app.StartGame(profile);
                }
                else
                {
                    app.Services.Profiles.Choose(profile);
                }

                break;
            case "many":
                app.Mixer.State = app.Mixer.State with
                {
                    Apps =
                    [
                        .. apps,
                        .. Enumerable.Range(1, 18).Select(number => App(
                            number, $"player{number}.exe", $"Media player {number}", MixerChannel.Media, isActive: number % 3 == 0, isMuted: number == 4, percent: number == 6 ? 35 : 100)),
                    ],
                };
                break;
            case "muted":
                app.Mixer.SetAllMuted(true);
                app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
                app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
                break;
            case "marks":
                app.Mixer.SetChannel(MixerChannel.Chat, new(100, IsMuted: true));
                app.Mixer.SetLeftAlone("steam.exe", true);
                app.Mixer.State = app.Mixer.State with
                {
                    Balance = -100,
                    Apps =
                    [
                        .. app.Mixer.State.Apps,
                        App(5, "outside.exe", "A game with quite a long name", MixerChannel.Game, percent: 100, isOutside: true),
                        App(-1, "all.exe", "No icon", MixerChannel.Game, percent: 40, isOutside: true),
                        App(6, "quiet.exe", "Muted player", MixerChannel.Media, isMuted: true),
                    ],
                };
                app.Services.Audio.SetMicrophoneOn(false);
                app.Services.Audio.SetLevel(EngineChannel.Sounds, 0.5);
                break;
            case "device":
                // It went on elsewhere.
                app.Mixer.State = app.Mixer.State with
                {
                    Apps = [.. apps.Select(shown => shown.Name != "Elden Ring" ? shown : shown with { Device = new(MixerDeviceKind.Chosen, "{monitor}"), StillOn = shown.Sessions[0] })],
                };
                break;
            case "no device":
                app.Mixer.State = app.Mixer.State with { CanChooseDevice = false };
                break;
            case "problem":
                app.Mixer.State = new() { Problem = MixerProblem.NoAccess };
                break;
            case "browser":
                app.Mixer.State = app.Mixer.State with
                {
                    Apps = [apps[0] with { Sessions = [new("Headphones", new(27, false), false, true), new("Speakers", new(5, false), false, true), new("Television", new(80, false), true, false)] }],
                    Changes = [new("Google Chrome", "Speakers", new(12, false), new(5, false))],
                };
                break;
            case "no changes":
                app.Mixer.State = app.Mixer.State with { Changes = [], DeviceChanges = [] };
                break;
        }
    }

    private static async Task OpenAsync(TestApp app, MainWindow window, string state)
    {
        using var driver = new MixerDriver(app, window);
        switch (state)
        {
            case "card" or "device" or "devices" or "no device" or "browser":
                driver.Open(state == "browser" ? "Google Chrome" : "Elden Ring");
                if (state == "devices")
                {
                    driver.Find<ComboBox>("DeviceBox").Focus();
                    driver.Press(Avalonia.Input.Key.F4);
                }

                break;
            case "menu":
                driver.Click(driver.Find<Button>("MoreButton"));
                break;
            case "drag":
                driver.Drag("Elden Ring", MixerChannel.Chat);
                break;
            case "changes" or "not kept" or "no changes" or "restore":
                app.Dialogs.Window = window;
                (state == "restore" ? Page(window).RestoreCommand : Page(window).ShowChangesCommand).Execute(null);
                await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(window) is { IsLoaded: true });
                if (state == "not kept")
                {
                    app.Mixer.CanKeep = false;
                    window.GetVisualDescendants().OfType<Button>().First(button => button.DataContext is MixerDeviceRow).Focus();
                    driver.Press(Avalonia.Input.Key.Space);
                }

                break;
        }

        SoundboardDriver.Settle();
        if (state is "card" or "device" or "devices" or "no device" or "browser" or "menu")
        {
            // Until then, Escape would go to the page.
            await TestApp.WaitUntilAsync(() => driver.Focused?.FindAncestorOfType<OverlayPopupHost>() is not null);
        }
    }

    private static async Task CloseAsync(TestApp app, MainWindow window, string state)
    {
        using var driver = new MixerDriver(app, window);
        if (state == "drag")
        {
            driver.Drop(new Point(5, window.Height - 5));
        }
        else if (state is "card" or "device" or "devices" or "no device" or "browser" or "menu" or "changes" or "not kept" or "no changes" or "restore")
        {
            driver.Press(Avalonia.Input.Key.Escape);
            if (state == "devices")
            {
                // The first one only closed the list.
                driver.Press(Avalonia.Input.Key.Escape);
            }

            await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(window) is null && !window.GetVisualDescendants().OfType<OverlayPopupHost>().Any());
        }
    }
}
