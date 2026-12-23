using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Editor;
using SoundNation.App.Soundboard;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core.Backups;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.Tests;

/// <summary>
/// The whole app without a mouse: every dialog, where the focus goes, and what the keys do in the window.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class KeyboardTests
{
    /// <summary>
    /// Opens each dialog from the keyboard, goes once around in it, and closes it with Escape.
    /// </summary>
    /// <param name="name">The dialog.</param>
    /// <param name="start">What the keyboard is on when it opens.</param>
    [AvaloniaTheory]
    [InlineData("new board", "Name")]
    [InlineData("rename board", "Name")]
    [InlineData("delete board", "Cancel")]
    [InlineData("delete sound", "Cancel")]
    [InlineData("delete sound in the menu", "Cancel")]
    [InlineData("sound without its file", "Find file...")]
    [InlineData("another file", "Cancel")]
    [InlineData("edit sound", "Name")]
    [InlineData("files not added", "Close")]
    [InlineData("export", "Name")]
    [InlineData("import", "Import")]
    [InlineData("refused pack", "Close")]
    [InlineData("restore", "Cancel")]
    [InlineData("delete backups", "Cancel")]
    [InlineData("feedback pair", "Cancel")]
    [InlineData("rename device", "Name")]
    [InlineData("save preset", "Name")]
    [InlineData("rename preset", "Name")]
    [InlineData("delete preset", "Cancel")]
    [InlineData("new profile", "Game 1")]
    [InlineData("new profile without programs", "Choose a file...")]
    [InlineData("add a game", "Game 1")]
    [InlineData("rename profile", "Name")]
    [InlineData("delete profile", "Cancel")]
    public async Task ADialogIsUsedWithTheKeyboard(string name, string start)
    {
        using var bench = await OpenAsync(name);
        var (app, window) = (bench.App, bench.Window);
        app.Dialogs.Window = window;
        var opener = Focused(window)!;
        var (library, settings) = (app.Services.Session.Snapshot, app.Settings.Current);

        var said = new List<string>();
        window.AddHandler(LiveText.SaidEvent, (_, e) => said.Add(e.Text));

        bench.OpenDialog();
        await TestApp.WaitUntilAsync(() => Dialog(window) is { } dialog && Focused(window)?.FindAncestorOfType<FAContentDialog>() == dialog);
        SoundboardDriver.Settle();
        var first = Focused(window)!;
        Assert.Equal(start, NameOf(first));
        Assert.Contains(said, text => text.StartsWith(app.Dialogs.Shown[^1], StringComparison.Ordinal));
        ScreenCheck.Check(window);

        // Tab goes to everything in it, in the order it is read, and round again.
        var seen = Tour(window, first);
        Assert.All(seen, control => Assert.NotNull(control.FindAncestorOfType<FAContentDialog>()));
        AssertAllReached(Dialog(window)!, seen);

        Press(window, Key.Escape);
        await TestApp.WaitUntilAsync(() => Dialog(window) is null);
        SoundboardDriver.Settle();
        Assert.Same(library, app.Services.Session.Snapshot);

        // The board that shows is saved a moment after the page opened, which can be now.
        Assert.Equal(settings with { Window = app.Settings.Current.Window }, app.Settings.Current);
        Assert.Same(opener, Focused(window));
    }

    /// <summary>Opens the dialogs that no picture is made of.</summary>
    [AvaloniaTheory]
    [InlineData("new board")]
    [InlineData("rename board")]
    [InlineData("delete board")]
    [InlineData("delete sound")]
    [InlineData("sound without its file")]
    [InlineData("another file")]
    [InlineData("files not added")]
    [InlineData("delete backups")]
    [InlineData("feedback pair")]
    [InlineData("save preset")]
    [InlineData("rename preset")]
    [InlineData("delete preset")]
    [InlineData("rename profile")]
    [InlineData("delete profile")]
    public async Task ADialogCanBeTranslated(string name)
    {
        using var language = PseudoLanguage.For(PseudoLanguage.Theme);
        using var bench = await OpenAsync(name);
        bench.App.Dialogs.Window = bench.Window;

        bench.OpenDialog();
        await TestApp.WaitUntilAsync(() => Dialog(bench.Window) is not null);

        ScreenCheck.Check(bench.Window);
    }

    [AvaloniaTheory]
    [InlineData(nameof(AppPage.Mixer))]
    [InlineData(nameof(AppPage.Soundboard))]
    [InlineData(nameof(AppPage.Microphone))]
    [InlineData(nameof(AppPage.Devices))]
    [InlineData(nameof(AppPage.Profiles))]
    [InlineData(nameof(AppPage.Hotkeys))]
    [InlineData(nameof(AppPage.Settings))]
    [InlineData(nameof(AppPage.Setup))]
    public async Task TabGoesThroughThePageAsItIsRead(string page)
    {
        using var bench = await OpenPageAsync(page);
        var window = bench.Window;
        Press(window, Key.Tab);
        var start = Focused(window)!;
        List<Control> seen = [start];

        // Beside or below the one before. The navigation, the page and the messages follow each other.
        while (true)
        {
            var before = seen[^1];
            Press(window, Key.Tab);
            var next = Focused(window);
            Assert.NotNull(next);
            if (next == start)
            {
                break;
            }

            Assert.False(seen.Contains(next), $"Tab goes round without {NameOf(start)}.");
            seen.Add(next);
            var (last, place) = (PlaceOf(before, window), PlaceOf(next, window));
            Assert.True(PartOf(before) != PartOf(next) || place.Bottom > last.Top || place.Left >= last.Right, $"{NameOf(next)} is above {NameOf(before)}, but comes after it.");
        }

        AssertAllReached(window, seen);
        Assert.Contains(Find<Button>(window, "NoticeAction"), seen);
        Assert.Contains(Find<Button>(window, "StatusDismiss"), seen);
    }

    /// <summary>Compares each control with and without the focus.</summary>
    [AvaloniaTheory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("contrast")]
    public async Task TheFocusCanBeSeen(string theme)
    {
        foreach (var page in new[] { nameof(AppPage.Mixer), nameof(AppPage.Soundboard), nameof(AppPage.Microphone), nameof(AppPage.Profiles), nameof(AppPage.Hotkeys), nameof(AppPage.Settings) })
        {
            using var bench = await OpenPageAsync(page, theme);
            var window = bench.Window;
            Press(window, Key.Tab);
            var start = Focused(window)!;
            do
            {
                var control = Focused(window)!;
                var place = PlaceOf(control, window).Inflate(4).Intersect(new(window.ClientSize));
                var with = Draw(window, place);
                window.FocusManager.Focus(null);
                SoundboardDriver.Settle();
                var without = Draw(window, place);
                Assert.True(
                    with.Zip(without).Count(pixel => Math.Abs(pixel.First - pixel.Second) > 40) > 60,
                    $"The focus on {NameOf(control)} cannot be seen on {page}.");
                control.Focus(NavigationMethod.Tab);
                Press(window, Key.Tab);
            }
            while (Focused(window) != start);
        }
    }

    [AvaloniaFact]
    public async Task F6GoesToTheMessageWhichStaysAndEscapeTakesItAway()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets");
        driver.Grid.FocusTile(1);
        app.Services.Notices.Show("Crickets is ready now.", "Play", () => { });
        SoundboardDriver.Settle();
        Assert.Equal("Crickets", driver.Focused);

        Press(driver.Window, Key.F6);
        Assert.Equal("NoticeAction", driver.Focused);
        Assert.True(app.Services.Notices.IsHeld);

        // Around: the navigation, the page, and back again.
        Press(driver.Window, Key.F6);
        Assert.Equal("Soundboard", driver.Focused);
        Assert.False(app.Services.Notices.IsHeld);
        Press(driver.Window, Key.F6);
        Assert.Equal("Search sounds", driver.Focused);
        Press(driver.Window, Key.F6, RawInputModifiers.Shift);
        Assert.Equal("Soundboard", driver.Focused);

        driver.Grid.FocusTile(1);
        Press(driver.Window, Key.F6);
        Press(driver.Window, Key.Escape);
        Assert.Null(app.Services.Notices.Text);
        Assert.Equal("Crickets", driver.Focused);
    }

    [AvaloniaFact]
    public async Task NoKeyLeavesADialogWhileAListOfItIsOpen()
    {
        using var bench = await OpenAsync("edit sound");
        var window = bench.Window;
        bench.App.Dialogs.Window = window;
        bench.OpenDialog();
        await TestApp.WaitUntilAsync(() => Dialog(window) is not null);
        SoundboardDriver.Settle();
        var editor = (SoundEditorViewModel)Dialog(window)!.GetVisualDescendants().OfType<SoundEditorView>().Single().DataContext!;
        editor.PageIndex = 1;
        SoundboardDriver.Settle();
        var box = Dialog(window)!.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible);
        box.Focus(NavigationMethod.Tab);
        Press(window, Key.F4);
        Assert.True(box.IsDropDownOpen);

        // The keys go to the list, wherever it is drawn.
        var item = box.ContainerFromIndex(0)!;
        item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = item, Key = Key.F6 });
        item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = item, Key = Key.F, KeyModifiers = KeyModifiers.Control });
        SoundboardDriver.Settle();

        Assert.True(box.IsDropDownOpen);
        Assert.True(Focused(window) is null || Focused(window)!.FindAncestorOfType<FAContentDialog>() is not null || Focused(window)!.FindAncestorOfType<OverlayPopupHost>() is not null);
    }

    /// <summary>
    /// Presses a button that goes away then.
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="next">Where the keyboard is afterwards. The backups are deleted on another thread: it is another button if they are gone at
    /// once than if the keyboard goes to their list first.</param>
    [AvaloniaTheory]
    [InlineData("NoticeAction", "Search sounds")]
    [InlineData("StatusDismiss", "Search sounds")]
    [InlineData("CancelCheckButton", "Play the test tone")]
    [InlineData("ClearSearchButton", "Search sounds")]
    [InlineData("MessageAction", "Search sounds")]
    [InlineData("CancelImportButton", "Search sounds")]
    [InlineData("DeleteBackupsButton", "Copy diagnostics", "Open the log folder")]
    public async Task TheFocusGoesToWhatIsNearWhenAButtonGoesAway(string button, params string[] next)
    {
        using var bench = await OpenAsync(button);
        var window = bench.Window;
        bench.App.Dialogs.Confirms = true;
        bench.Focus<Button>(button);

        Press(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => !window.GetVisualDescendants().OfType<Button>().Any(other => other.Name == button && other.IsEffectivelyVisible)
            && Focused(window) is not null);

        Assert.Contains(NameOf(Focused(window)!), next);
    }

    [AvaloniaFact]
    public async Task ABoardsMenuOpensWithTheMenuKeyAndGivesTheFocusBack()
    {
        using var bench = await OpenAsync("rename board");
        var (window, library) = (bench.Window, bench.App.Services.Session.Snapshot);
        var tab = Focused(window);

        Press(window, Key.Apps);
        Assert.IsType<MenuItem>(Focused(window));
        Press(window, Key.Escape);

        Assert.Same(tab, Focused(window));
        Assert.Same(library, bench.App.Services.Session.Snapshot);
    }

    [AvaloniaFact]
    public async Task TheArrowKeysChangeTheSliders()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var size = driver.Page.TileSize;
        driver.Find<Slider>("TileSizeSlider").Focus(NavigationMethod.Tab);
        Press(driver.Window, Key.Right);
        Assert.Equal(size + 4, driver.Page.TileSize);

        var volume = driver.View.GetVisualDescendants().OfType<Slider>().First(slider => slider.Name == "PART_Slider");
        volume.Focus(NavigationMethod.Tab);
        var before = volume.Value;
        Press(driver.Window, Key.Left);
        Assert.InRange(volume.Value, 0, before - 1);
        Press(driver.Window, Key.Home);
        Assert.Equal(0, volume.Value);
        Press(driver.Window, Key.End);
        Assert.Equal(volume.Maximum, volume.Value);
    }

    /// <summary>
    /// Presses a hotkey that is an ordinary letter, on the page and while a name is typed.
    /// </summary>
    [AvaloniaFact]
    public async Task ALetterThatIsAHotkeyOnlyTypesInATextBox()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        app.Services.Hotkeys.Set(driver.Id("Airhorn"), HotkeySetting.For(Chord.Parse("K")));
        app.Services.Hotkeys.Set(HotkeyAction.StopAll, HotkeySetting.For(Chord.Parse("F5")));
        driver.Window.Activate();

        driver.Find<TextBox>("SearchBox").Focus();
        app.Hotkeys.Press("K");
        SoundboardDriver.Settle();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        driver.Grid.FocusTile(0);
        app.Hotkeys.Press("K");
        SoundboardDriver.Settle();
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        // One that types nothing works there too.
        driver.Find<TextBox>("SearchBox").Focus();
        app.Hotkeys.Press("F5");
        SoundboardDriver.Settle();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        // As with a real key, a lot happens before it is let go.
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        SoundboardDriver.Settle();
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }

    private static Control? Focused(Window window) => window.FocusManager!.GetFocusedElement() as Control;

    private static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static FAContentDialog? Dialog(Window window) => window.GetVisualDescendants().OfType<FAContentDialog>().SingleOrDefault();

    /// <summary>Presses Tab until the focus is back where it was.</summary>
    private static List<Control> Tour(Window window, Control start)
    {
        List<Control> seen = [start];
        while (true)
        {
            Press(window, Key.Tab);
            var next = Focused(window);
            Assert.NotNull(next);
            if (next == start)
            {
                return seen;
            }

            Assert.False(seen.Contains(next), $"Tab goes round without {NameOf(start)}: {string.Join(", ", seen.Select(NameOf))}");
            seen.Add(next);
        }
    }

    // Of a list or a set of choices, Tab goes to one, and the arrows to the others.
    private static void AssertAllReached(Visual part, List<Control> seen)
    {
        var groups = seen.Where(control => control is ListBoxItem or RadioButton or TabStripItem or SoundTile).Select(control => control.GetVisualParent()).ToList();
        Assert.Empty(part.GetVisualDescendants().OfType<Control>()
            .Where(control => control is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && KeyboardNavigation.GetIsTabStop(control)
                && !seen.Contains(control) && !groups.Contains(control.GetVisualParent()))
            .Select(control => $"{control.GetType().Name} {NameOf(control)}"));
    }

    /// <summary>Goes down in the menu that is open to an entry, and chooses it.</summary>
    private static void ChooseInMenu(Window window, string entry)
    {
        for (var i = 0; (Focused(window) as MenuItem)?.Header as string != entry; i++)
        {
            Assert.True(i < 20, $"The arrow keys do not reach {entry}.");
            Press(window, Key.Down);
        }

        Press(window, Key.Enter);
    }

    private static T Find<T>(Window window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name && control.IsEffectivelyVisible);

    private static Rect PlaceOf(Visual visual, Visual window) =>
        new Rect(visual.Bounds.Size).TransformToAABB(visual.TransformToVisual(window)!.Value);

    private static Visual PartOf(Visual visual) => visual.GetVisualAncestors()
        .First(parent => parent is UserControl or Window || (parent as Control)?.Name is "Notice" or "StatusStrip" or "Navigation");

    /// <summary>Draws a part of the window.</summary>
    /// <returns>The red, green and blue of each point, and what is between.</returns>
    private static byte[] Draw(MainWindow window, Rect place)
    {
        using var picture = TestApp.Draw(window);
        var area = PixelRect.FromRect(place, 1).Intersect(new(picture.PixelSize));
        var points = new byte[area.Width * area.Height * 4];
        var memory = GCHandle.Alloc(points, GCHandleType.Pinned);
        try
        {
            picture.CopyPixels(area, memory.AddrOfPinnedObject(), points.Length, area.Width * 4);
        }
        finally
        {
            memory.Free();
        }

        return points;
    }

    // All of the effects on the voice, so that everything on the Microphone page is there.
    private static AppSettings WithOwnPreset => TestApp.SetUp with
    {
        Audio = TestApp.SetUp.Audio with
        {
            Voice = new()
            {
                On = true,
                Preset = "mine",
                Presets = [new() { Id = "mine", Name = "Evening", Effects = new VoiceEffectSettings().With(VoicePresets.All[2].Effects) }],
                Effects = new VoiceEffectSettings().With(VoicePresets.All[2].Effects with { Gain = 3 }),
            },
        },
    };

    // A page with sounds, a board, a message at the bottom and one at the top.
    private static async Task<Bench> OpenPageAsync(string page, string theme = "dark")
    {
        var bench = new Bench();
        var app = bench.Use(new TestApp(WithOwnPreset, backupReport: new(RestoreOutcome.Restored, BackupParts.Library | BackupParts.Settings)));
        await app.StartAsync();
        await app.AddSoundsAsync("Airhorn", "Crickets");
        await app.Services.Devices.Load();
        bench.Show(app, AppPage.Soundboard, theme).AddBoard("Fun", "Airhorn");
        if (page is nameof(AppPage.Profiles) or nameof(AppPage.Mixer))
        {
            app.Services.Profiles.Choose(app.Services.Profiles.Create("My game", "game.exe"));
        }

        app.Services.NavigateTo(Enum.Parse<AppPage>(page));
        if (((MainWindowViewModel)bench.Window.DataContext!).CurrentPage is MicrophonePageViewModel microphone)
        {
            microphone.Voice.IsMoreOpen = true;
        }

        app.Services.Notices.Show("Airhorn is ready now.", "Play", () => { });
        SoundboardDriver.Settle();
        return bench;
    }

    // Shows the page that a dialog or a button belongs to, with the focus on what opens the dialog.
    private static async Task<Bench> OpenAsync(string name)
    {
        var bench = new Bench();
        var app = bench.Use(new TestApp());
        switch (name)
        {
            case "restore" or "delete backups" or "DeleteBackupsButton":
                await app.StartAsync();
                await app.AddSoundsAsync("Airhorn");
                app.Quit();
                Directory.CreateDirectory(app.Services.Paths.SettingsDirectory);
                await File.WriteAllTextAsync(app.Services.Paths.SettingsFilePath, "{}", TestContext.Current.CancellationToken);
                new BackupStore(app.Services.Paths.LibraryDirectory, app.Services.Paths.SettingsFilePath).RunAtStart("1.0.0");
                app = bench.Use(new TestApp(directory: app.Directory));
                await app.StartAsync();
                bench.Show(app, AppPage.Settings);
                await TestApp.WaitUntilAsync(() => bench.Window.GetVisualDescendants().OfType<ListBox>().Any(list => list is { Name: "BackupList", IsEffectivelyVisible: true }));
                SoundboardDriver.Settle();
                if (name == "restore")
                {
                    Find<ListBox>(bench.Window, "BackupList").ContainerFromIndex(0)!.Focus(NavigationMethod.Tab);
                    Press(bench.Window, Key.Space);
                }

                bench.Focus<Button>(name == "restore" ? "RestoreButton" : "DeleteBackupsButton");
                bench.OpenDialog = () => Press(bench.Window, Key.Enter);
                return bench;

            case "NoticeAction" or "StatusDismiss":
                return await OpenPageAsync(nameof(AppPage.Soundboard));

            case "CancelCheckButton":
                var check = bench.Use(new SetupBench(SetupBench.Done));
                await check.ShowAsync(AppPage.Devices);
                bench.Take(check.App, check.Window);
                bench.Focus<Button>("StartCheckButton");
                Press(check.Window, Key.Enter);
                return bench;

            case "rename device":
                app = bench.Use(new TestApp(SetupBench.Done));
                app.Catalog.Devices = [SetupBench.Headphones];
                await app.StartAsync();
                await app.Services.Devices.Load();
                bench.Show(app, AppPage.Devices);
                app.Services.DeviceNames.Set(SetupBench.Headphones.Id, "My headset");
                SoundboardDriver.Settle();
                bench.Window.GetVisualDescendants().OfType<Button>().First(button => button is { Name: "RenameButton", IsEffectivelyVisible: true }).Focus(NavigationMethod.Tab);
                bench.OpenDialog = () => Press(bench.Window, Key.Enter);
                return bench;

            case "save preset" or "rename preset" or "delete preset":
                app = bench.Use(new TestApp(WithOwnPreset));
                await app.StartAsync();
                bench.Show(app, AppPage.Microphone);
                bench.Focus<Button>(name == "save preset" ? "SavePresetButton" : "MoreButton");
                bench.OpenDialog = () =>
                {
                    Press(bench.Window, Key.Enter);
                    if (name != "save preset")
                    {
                        ChooseInMenu(bench.Window, name == "rename preset" ? Texts.DeviceName_Rename : Texts.VoiceEffects_Delete);
                    }
                };
                return bench;

            case "new profile" or "new profile without programs" or "add a game" or "rename profile" or "delete profile":
                await app.StartAsync();
                if (name != "new profile without programs")
                {
                    app.Names.AddRange(["Game 1", "Game 2"]);
                    app.FindPrograms = () => [new("game1.exe", "Game 1", "", true), new("game2.exe", "Game 2", "", false)];
                }

                app.Services.Profiles.Choose(app.Services.Profiles.Create("My game", "game.exe"));
                bench.Show(app, AppPage.Profiles);
                bench.Focus<Button>(name switch { "add a game" => "AddGameButton", "rename profile" or "delete profile" => "MoreButton", _ => "NewProfileButton" });
                bench.OpenDialog = () =>
                {
                    Press(bench.Window, Key.Enter);
                    if (name is "rename profile" or "delete profile")
                    {
                        ChooseInMenu(bench.Window, name == "rename profile" ? Texts.DeviceName_Rename : Texts.Common_Delete);
                    }
                };
                return bench;

            case "feedback pair":
                app = bench.Use(new TestApp(SetupBench.Done with
                {
                    Audio = SetupBench.Done.Audio with { Microphone = TestApp.Choose(SetupBench.CableOutput) },
                }));
                app.Catalog.Devices = [SetupBench.Headphones, SetupBench.CableInput, SetupBench.CableOutput];
                app.Engine.Problems[EndpointRole.Microphone] = EndpointProblem.FeedbackLoop;
                await app.StartAsync();
                await app.Services.Devices.Load();
                bench.Show(app, AppPage.Devices);
                bench.Focus<Button>("UseAnywayButton");
                bench.OpenDialog = () => Press(bench.Window, Key.Space);
                return bench;
        }

        await app.StartAsync();
        await app.AddSoundsAsync("Airhorn", "Crickets");
        var driver = bench.Show(app, AppPage.Soundboard);
        driver.AddBoard("Fun", "Airhorn", "Crickets");
        switch (name)
        {
            case "new board":
                bench.Focus<Button>("AddBoardButton");
                bench.OpenDialog = () => Press(bench.Window, Key.Enter);
                break;
            case "rename board" or "delete board":
                driver.Tab("Fun").Focus(NavigationMethod.Tab);
                bench.OpenDialog = () => Press(bench.Window, name == "rename board" ? Key.F2 : Key.Delete);
                break;
            case "export":
                bench.Focus<Button>("BoardMenuButton");
                bench.OpenDialog = () =>
                {
                    Press(bench.Window, Key.Enter);
                    ChooseInMenu(bench.Window, Texts.Menu_Export);
                };
                break;
            case "files not added" or "import" or "refused pack":
                var folder = Directory.CreateDirectory(Path.Combine(app.Directory, "picked")).FullName;
                var file = Path.Combine(folder, name == "files not added" ? "Letter.wav" : "Fun.snpack");
                app.Names.Add(Path.GetFileName(file));
                if (name == "import")
                {
                    await (await PackExport.PrepareAsync(driver.Library, [driver.Id("Airhorn")])).WriteAsync(
                        file, new() { Name = "Fun" }, cancellationToken: TestContext.Current.CancellationToken);
                }
                else
                {
                    await File.WriteAllTextAsync(file, "Neither a sound nor a pack.", TestContext.Current.CancellationToken);
                }

                driver.Page.Pick = _ => Task.FromResult<IReadOnlyList<string>>([file]);
                bench.Focus<Button>("AddSoundsButton");
                bench.OpenDialog = () =>
                {
                    Press(bench.Window, Key.Space);
                    ChooseInMenu(bench.Window, name == "files not added" ? Texts.Soundboard_AddFiles : Texts.Menu_ImportPack);
                };
                break;
            case "ClearSearchButton" or "MessageAction":
                driver.Page.SearchText = "Nothing";
                SoundboardDriver.Settle();
                break;
            case "CancelImportButton":
                _ = driver.Page.DropAsync(driver.CreateFiles([.. Enumerable.Range(0, 1000).Select(i => $"S{i}")]));
                await TestApp.WaitUntilAsync(() => driver.Page.Import.Completed > 0);
                SoundboardDriver.Settle();
                break;
            default:
                driver.Page.SelectedTab = driver.Page.Tabs[0];
                SoundboardDriver.Settle();
                if (name is "sound without its file" or "another file")
                {
                    driver.LoseFiles();
                    var other = driver.CreateFiles("Other");
                    app.Names.Add("Other.wav");
                    driver.Page.Pick = _ => Task.FromResult<IReadOnlyList<string>>(other);
                }

                driver.Grid.FocusTile(1);
                bench.OpenDialog = () =>
                {
                    if (name is "delete sound in the menu" or "another file")
                    {
                        Press(bench.Window, Key.Apps);
                        ChooseInMenu(bench.Window, name == "another file" ? Texts.Soundboard_FindFile : Texts.Common_DeleteSound);
                    }
                    else
                    {
                        Press(bench.Window, name switch { "edit sound" => Key.F2, "delete sound" => Key.Delete, _ => Key.Enter });
                    }
                };
                break;
        }

        return bench;
    }

    private sealed class Bench : IDisposable
    {
        private readonly List<IDisposable> _parts = [];

        public TestApp App { get; private set; } = null!;

        public MainWindow Window { get; private set; } = null!;

        /// <summary>Gets or sets what opens the dialog, with the keyboard only.</summary>
        public Action OpenDialog { get; set; } = () => { };

        public T Use<T>(T part)
            where T : IDisposable
        {
            _parts.Add(part);
            return part;
        }

        public void Take(TestApp app, MainWindow window) => (App, Window) = (app, window);

        public SoundboardDriver Show(TestApp app, AppPage page, string theme = "dark")
        {
            var driver = Use(new SoundboardDriver(app, PlayerBarTests.Themes.Named(theme)));
            Take(app, driver.Window);
            app.Services.NavigateTo(page);
            SoundboardDriver.Settle();
            return driver;
        }

        public void Focus<T>(string name)
            where T : Control =>
            Assert.True(Find<T>(Window, name).Focus(NavigationMethod.Tab));

        public void Dispose()
        {
            _parts.Reverse();
            _parts.ForEach(part => part.Dispose());
        }
    }
}
