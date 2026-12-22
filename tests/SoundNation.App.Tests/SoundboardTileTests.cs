using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Editor;
using SoundNation.App.Soundboard;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

/// <summary>
/// The tiles: what they show, what a click does, and the way around them with the keyboard.
/// </summary>
public sealed class SoundboardTileTests
{
    [AvaloniaFact]
    public async Task AClickPlaysTheSoundAndAnotherOneStopsIt()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets");
        var tile = driver.Tile("Airhorn");
        Assert.Null(SoundboardDriver.StatusOf(tile));

        driver.Click(tile);
        driver.Poll();
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
        Assert.Equal(TileState.Playing, driver.Model("Airhorn").State);
        Assert.Equal("Playing", SoundboardDriver.StatusOf(tile));
        Assert.Null(SoundboardDriver.StatusOf(driver.Tile("Crickets")));

        driver.Click(tile);
        driver.Poll();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(SoundboardDriver.StatusOf(tile));
    }

    [AvaloniaFact]
    public async Task ATileShowsHowFarItsSoundIsAndWhenItPauses()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var model = driver.Model("Airhorn");
        driver.Click(driver.Tile("Airhorn"));
        var voice = VoiceOf(app);

        app.Engine.Move(voice.Voice, voice.Duration / 2);
        driver.Poll();
        Assert.Equal(0.5, model.Progress, 0.001);

        app.Engine.PauseSound(voice.Voice);
        driver.Poll();
        Assert.Equal("Paused", SoundboardDriver.StatusOf(driver.Tile("Airhorn")));

        app.Engine.End(voice.Voice);
        driver.Poll();
        Assert.Equal((TileState.Ready, 0), (model.State, model.Progress));
    }

    [AvaloniaFact]
    public async Task ATileShowsThatItsSoundIsBeingLoaded()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(60) };
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var cache = app.Services.Session.Cache!;
        var budget = cache.MemoryBudgetBytes;
        cache.MemoryBudgetBytes = 1;
        cache.MemoryBudgetBytes = budget;

        app.Services.Playback.Press(driver.Id("Airhorn"));
        Assert.Equal("Loading", SoundboardDriver.StatusOf(driver.Tile("Airhorn")));
        SoundboardDriver.Settle();
        Assert.Single(driver.Tile("Airhorn").GetVisualDescendants().OfType<FAProgressRing>());

        app.Services.Playback.Press(driver.Id("Airhorn"));
        Assert.Null(SoundboardDriver.StatusOf(driver.Tile("Airhorn")));
        await cache.PreloadAsync([driver.Id("Airhorn")]);
    }

    // The page is polled many times a second for as long as it is open.
    [AvaloniaFact]
    public async Task AFrameInWhichSoundsGoOnPlayingAllocatesNothing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Airhorn", "Crickets", "Quack");
        var page = new ViewModels.Pages.SoundboardPageViewModel(app.Services);
        app.Services.Poll.IsWindowVisible = true;
        page.OnNavigatedTo();
        page.PlayerBar.OnNavigatedFrom();
        foreach (var id in ids)
        {
            app.Services.Playback.Play(id);
        }

        var voices = new VoiceInfo[3];
        Assert.Equal(3, app.Engine.GetVoices(voices));
        Tick(0);
        Tick(1);
        app.Services.Poll.Tick();
        var before = GC.GetAllocatedBytesForCurrentThread();
        app.Services.Poll.Tick();
        var idle = GC.GetAllocatedBytesForCurrentThread() - before;

        // Moving a sound allocates in the fake engine, so only the tick is measured.
        var moving = 0L;
        for (var i = 2; i < 100; i++)
        {
            moving += Tick(i);
        }

        Assert.Equal((0, 0), (idle, moving));
        Assert.True(page.Tiles.All(tile => tile.Progress > 0.9));
        page.OnNavigatedFrom();

        long Tick(int step)
        {
            foreach (var voice in voices)
            {
                app.Engine.Move(voice.Voice, voice.Duration * step / 100);
            }

            var start = GC.GetAllocatedBytesForCurrentThread();
            app.Services.Poll.Tick();
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }

    [AvaloniaFact]
    public async Task TheStarMakesAFavoriteAndDoesNotPlay()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var star = driver.Tile("Airhorn").GetVisualDescendants().OfType<Button>().Single();
        Assert.False(star.IsVisible);

        driver.Hover(driver.PointOn(driver.Tile("Airhorn")));
        Assert.True(star.IsVisible);
        driver.Click(star);

        Assert.True(driver.Model("Airhorn").IsFavorite);
        Assert.Equal("Favorite", SoundboardDriver.StatusOf(driver.Tile("Airhorn")));
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        // A favorite shows its star without the mouse.
        driver.Hover(new(5, 5));
        Assert.True(star.IsVisible);
        driver.Click(star);
        Assert.False(driver.Model("Airhorn").IsFavorite);
    }

    [AvaloniaTheory]
    [InlineData(MediaState.Missing, "File missing")]
    [InlineData(MediaState.Damaged, "File damaged")]
    [InlineData(MediaState.Unsupported, "Cannot be played on this PC")]
    public async Task ASoundThatCannotBePlayedSaysWhyWhenItIsClicked(MediaState state, string status)
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        if (state == MediaState.Missing)
        {
            driver.LoseFiles();
        }
        else
        {
            driver.Library.SetMediaState(driver.Snapshot.Sounds[0].Media!, state);
            SoundboardDriver.Settle();
        }

        var tile = driver.Tile("Airhorn");
        Assert.Equal(status, SoundboardDriver.StatusOf(tile));
        Assert.NotNull(AutomationProperties.GetHelpText(tile));
        FAContentDialog? shown = null;
        app.Dialogs.OnShow = dialog =>
        {
            shown = dialog;
            return FAContentDialogResult.None;
        };

        driver.Click(tile);
        await TestApp.WaitUntilAsync(() => shown is not null);

        Assert.Equal("Airhorn cannot be played", shown!.Title);
        Assert.Equal("Find file...", shown.PrimaryButtonText);
        Assert.True(shown.IsPrimaryButtonEnabled);
        Assert.Contains("Airhorn.wav", ((TextBlock)shown.Content!).Text, StringComparison.Ordinal);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    // As when the drive it was on is there again.
    [AvaloniaFact]
    public async Task AMissingSoundThatIsBackPlaysWhenItIsClicked()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var file = Assert.Single(Directory.GetFiles(Path.Combine(app.Services.Paths.LibraryDirectory, "media")));
        var content = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        driver.LoseFiles();
        Assert.Equal(TileState.Missing, driver.Model("Airhorn").State);
        await File.WriteAllBytesAsync(file, content, TestContext.Current.CancellationToken);

        driver.Click(driver.Tile("Airhorn"));
        await TestApp.WaitUntilAsync(() => app.Engine.ActiveVoiceCount == 1);

        Assert.Empty(app.Dialogs.Shown);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindFileTakesOtherContentOnlyWhenTheUserConfirmsIt(bool confirms)
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        driver.LoseFiles();
        var other = driver.CreateFiles("Other")[0];
        driver.Page.Pick = _ => Task.FromResult<IReadOnlyList<string>>([other]);
        app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;
        app.Dialogs.Confirms = confirms;

        driver.Click(driver.Tile("Airhorn"));
        await TestApp.WaitUntilAsync(() => app.Dialogs.Shown.Count == 2 && (!confirms || app.Services.Notices.Text is not null));
        SoundboardDriver.Settle();

        Assert.Equal("Use another file for Airhorn?", app.Dialogs.Shown[1]);
        Assert.Equal(confirms ? TileState.Ready : TileState.Missing, driver.Model("Airhorn").State);
        Assert.Equal(confirms ? "Airhorn can be played again." : null, app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task FindFileTakesTheOriginalWithoutAskingAndSaysWhenAFileIsNoSound()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        var file = driver.CreateFiles("Airhorn")[0];
        await driver.Page.DropAsync([file]);
        SoundboardDriver.Settle();
        driver.LoseFiles();

        var text = Path.ChangeExtension(file, ".txt");
        await File.WriteAllTextAsync(text, "No sound.", TestContext.Current.CancellationToken);
        driver.Page.Pick = _ => Task.FromResult<IReadOnlyList<string>>([text]);
        app.Dialogs.Confirms = true;
        await driver.Page.FindFileAsync(driver.Model("Airhorn"));
        Assert.Equal("SoundNation does not import this kind of file.", app.Services.Notices.Text);

        app.Dialogs.Shown.Clear();
        driver.Page.Pick = _ => Task.FromResult<IReadOnlyList<string>>([file]);
        await driver.Page.FindFileAsync(driver.Model("Airhorn"));
        SoundboardDriver.Settle();
        Assert.Empty(app.Dialogs.Shown);
        Assert.Equal(TileState.Ready, driver.Model("Airhorn").State);
    }

    [AvaloniaFact]
    public async Task TheKeyboardGoesFromTileToTileAndPlays()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, [.. Enumerable.Range(0, 12).Select(i => $"S{i}")]);
        Assert.Equal(5, driver.Grid.Columns);
        driver.Grid.FocusTile(0);

        foreach (var (key, name) in new[]
        {
            (Key.Right, "S1"), (Key.Down, "S6"), (Key.Down, "S11"), (Key.Down, "S11"), (Key.Up, "S6"), (Key.Left, "S5"),
            (Key.End, "S11"), (Key.Right, "S11"), (Key.Home, "S0"), (Key.Left, "S0"), (Key.Up, "S0"), (Key.PageDown, "S10"),
            (Key.PageUp, "S0"), (Key.Right, "S1"), (Key.Right, "S2"), (Key.Right, "S3"), (Key.Down, "S8"), (Key.Down, "S11"),
        })
        {
            driver.Press(key);
            Assert.Equal(name, driver.Focused);
        }

        driver.Press(Key.Enter);
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
        driver.Press(Key.Space);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        // One stop for the Tab key, which comes back to the same tile.
        driver.Press(Key.Tab);
        Assert.DoesNotContain(driver.Focused, driver.Names);
        driver.Press(Key.Tab, RawInputModifiers.Shift);
        Assert.Equal("S11", driver.Focused);
    }

    [AvaloniaFact]
    public async Task F2EditsAndDeleteAsksBeforeItDeletes()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets", "Quack");
        driver.Click(driver.Tile("Crickets"));
        driver.Poll();

        driver.Press(Key.F2);
        Assert.Equal(["Edit sound"], app.Dialogs.Shown);

        driver.Press(Key.Delete);
        Assert.Equal("Delete Crickets?", app.Dialogs.Shown[^1]);
        Assert.Equal(["Airhorn", "Crickets", "Quack"], driver.Names);

        // It stops, and the next one takes its place with the focus.
        app.Dialogs.Confirms = true;
        driver.Press(Key.Delete);
        Assert.Equal(["Airhorn", "Quack"], driver.Names);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Equal("Quack", driver.Focused);

        driver.Press(Key.Delete);
        Assert.Equal("Airhorn", driver.Focused);
        driver.Press(Key.Delete);
        Assert.Empty(driver.Names);
        Assert.Equal("All sounds", driver.Focused);
    }

    [AvaloniaFact]
    public async Task DeleteOnABoardOnlyTakesTheSoundOffItAndCanBePutBack()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets", "Quack");
        var board = driver.AddBoard("Fun", "Airhorn", "Crickets", "Quack");
        driver.Grid.FocusTile(1);

        driver.Press(Key.Delete);
        Assert.Equal(["Airhorn", "Quack"], driver.SoundsOn(board));
        Assert.Equal("Quack", driver.Focused);
        Assert.Equal(3, driver.Snapshot.Sounds.Length);
        Assert.Empty(app.Dialogs.Shown);

        app.Services.Notices.ActCommand.Execute(null);
        SoundboardDriver.Settle();
        Assert.Equal(["Airhorn", "Crickets", "Quack"], driver.Names);
    }

    [AvaloniaFact]
    public async Task DeleteInTheFavoritesOnlyRemovesTheStar()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets");
        driver.Page.ToggleFavorite(driver.Model("Crickets"));
        driver.Page.SelectedTab = driver.Page.Tabs[1];
        SoundboardDriver.Settle();
        Assert.Equal(["Crickets"], driver.Names);
        driver.Grid.FocusTile(0);

        driver.Press(Key.Delete);

        Assert.Empty(driver.Names);
        Assert.Equal(2, driver.Snapshot.Sounds.Length);
        Assert.Equal("There are no favorites yet.", driver.Find<TextBlock>("MessageText").Text);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMenuOfATileOpensWithTheMouseAndTheKeyboard(bool withKeyboard)
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets");
        driver.AddBoard("My_board", "Airhorn");
        driver.Page.SelectedTab = driver.Page.Tabs[0];
        SoundboardDriver.Settle();
        OpenMenu(driver, "Crickets", withKeyboard);

        driver.Choose("Add to board", "My__board");
        Assert.Equal(["Airhorn", "Crickets"], driver.SoundsOn(driver.Snapshot.Boards[0].Id));

        OpenMenu(driver, "Crickets", withKeyboard);
        driver.Choose("Add to favorites");
        Assert.True(driver.Model("Crickets").IsFavorite);

        OpenMenu(driver, "Crickets", withKeyboard);
        driver.Choose("Play");
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
        driver.Poll();
        OpenMenu(driver, "Crickets", withKeyboard);
        driver.Choose("Stop");
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        OpenMenu(driver, "Crickets", withKeyboard);
        driver.Choose("Delete sound...");
        Assert.Equal("Delete Crickets?", app.Dialogs.Shown[^1]);
    }

    [AvaloniaFact]
    public async Task TheMenuStopsASoundThatAPressWouldOnlyPause()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        app.Services.Session.TryEdit(library => library.SetSoundPlay(driver.Id("Airhorn"), new() { Mode = PlayMode.Pause }));
        SoundboardDriver.Settle();
        driver.Click(driver.Tile("Airhorn"));
        driver.Click(driver.Tile("Airhorn"));
        Assert.Equal(VoicePlayState.Paused, VoiceOf(app).State);

        OpenMenu(driver, "Airhorn", withKeyboard: true);
        driver.Choose("Stop");

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task TheMenuLetsTheUserListenAlone()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        driver.Choose("Listen (only you hear it)");
        Assert.Equal(AudioOutputs.Me, VoiceOf(app).PlayingOn);
        driver.Poll();

        // It can still be played for everybody.
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        Assert.True(driver.MenuItemNamed("Play").IsEnabled);
        driver.Choose("Stop listening");
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        driver.LoseFiles();
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        Assert.False(driver.MenuItemNamed("Listen (only you hear it)").IsEnabled);
        driver.Press(Key.Escape);
    }

    [AvaloniaFact]
    public async Task AClickOnASoundThatOnlyTheUserHearsEndsThatAndNeverSendsItToOthers()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var id = driver.Id("Airhorn");
        app.Services.Playback.Preview(id);
        driver.Poll();
        Assert.Equal(TileState.Listening, driver.Model("Airhorn").State);
        Assert.Equal("Playing for you only", SoundboardDriver.StatusOf(driver.Tile("Airhorn")));
        Assert.Equal("Only for you", driver.Page.PlayerBar.StateText);
        using (var picture = TestApp.Capture(driver.Window))
        {
            PlayerBarTests.Themes.Keep(picture, "soundboard-listening");
        }

        driver.Click(driver.Tile("Airhorn"));
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        // Also when it ended by itself and the tile does not know yet.
        app.Services.Playback.Preview(id);
        driver.Poll();
        app.Services.Playback.StopPreview(id);
        driver.Page.ClickCommand.Execute(driver.Model("Airhorn"));
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        // The menu says what it does.
        app.Services.Playback.Preview(id);
        driver.Poll();
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        driver.Choose("Play");
        Assert.Equal(AudioOutputs.Both, VoiceOf(app).PlayingOn);
    }

    [AvaloniaFact]
    public async Task StopListeningStartsNothingWhenItEndedWhileTheMenuWasOpen()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        app.Services.Playback.Preview(driver.Id("Airhorn"));
        driver.Poll();
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        app.Services.Playback.StopAll();

        driver.Choose("Stop listening");

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task ATileShowsAndTellsItsHotkeyAndTheMenuOpensTheEditorThere()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets");
        var tile = driver.Tile("Airhorn");
        Assert.False(Badge().IsEffectivelyVisible);
        Assert.Null(AutomationProperties.GetHelpText(tile));

        app.Services.Hotkeys.Set(driver.Id("Airhorn"), HotkeySetting.For(Chord.Parse("Ctrl+F6")));
        SoundboardDriver.Settle();
        Assert.True(Badge().IsEffectivelyVisible);
        Assert.Equal("Ctrl+F6", Badge().Text);
        Assert.Equal("Hotkey: Ctrl + F6", AutomationProperties.GetHelpText(tile));
        Assert.Equal("Airhorn", AutomationProperties.GetName(tile));

        driver.LoseFiles();
        Assert.Equal("Press to see what you can do. Hotkey: Ctrl + F6", AutomationProperties.GetHelpText(tile));

        var page = -1;
        app.Dialogs.OnShow = dialog =>
        {
            page = ((SoundEditorViewModel)((SoundEditorView)dialog.Content!).DataContext!).PageIndex;
            return FAContentDialogResult.None;
        };
        OpenMenu(driver, "Airhorn", withKeyboard: true);
        driver.Choose("Hotkey and playing...");
        Assert.Equal(SoundEditorViewModel.PlayingPage, page);

        TextBlock Badge() => tile.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "PART_Hotkey");
    }

    [AvaloniaFact]
    public async Task TheMenuPutsASoundOnANewBoardAndLeavesTheOpenTab()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        app.Dialogs.OnShow = dialog =>
        {
            ((TextBox)dialog.Content!).Text = "Fun";
            return FAContentDialogResult.Primary;
        };

        OpenMenu(driver, "Airhorn", withKeyboard: true);
        driver.Choose("Add to board", "New board...");

        Assert.Equal(["All sounds", "Favorites", "Fun"], driver.TabNames);
        Assert.Equal(["Airhorn"], driver.SoundsOn(driver.Snapshot.Boards[0].Id));
        Assert.Equal("All sounds", driver.Page.SelectedTab!.Name);
    }

    // Whatever happens to the library, the focus stays on the sound, not on the place.
    [AvaloniaFact]
    public async Task TheFocusStaysOnTheSoundWhenOthersComeAndGo()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets", "Quack", "Ding");
        driver.AddBoard("Fun", "Airhorn", "Crickets", "Quack", "Ding");
        driver.Grid.FocusTile(2);
        Assert.Equal("Quack", driver.Focused);

        app.Services.Session.TryEdit(library => library.RemoveSounds([driver.Id("Airhorn")]));
        SoundboardDriver.Settle();
        Assert.Equal("Quack", driver.Focused);

        app.Services.Session.TryEdit(library => library.MoveInBoard(driver.Snapshot.Boards[0].Id, driver.Id("Ding"), driver.Id("Crickets")));
        SoundboardDriver.Settle();
        Assert.Equal(["Ding", "Crickets", "Quack"], driver.Names);
        Assert.Equal("Quack", driver.Focused);

        app.Services.Session.TryEdit(library => library.RenameSound(driver.Id("Quack"), "Duck"));
        SoundboardDriver.Settle();
        Assert.Equal("Duck", driver.Focused);

        await driver.Page.DropAsync(driver.CreateFiles("Goat"));
        SoundboardDriver.Settle();
        Assert.Equal(["Ding", "Crickets", "Duck", "Goat"], driver.Names);
        Assert.Equal("Duck", driver.Focused);
    }

    // The control of the focused tile is kept while it is out of view, and has to follow its sound.
    [AvaloniaFact]
    public async Task TheFocusedTileCanChangeItsPlaceWhileItIsOutOfView()
    {
        using var app = new TestApp();
        string[] names = [.. Enumerable.Range(0, 60).Select(i => $"S{i}")];
        using var driver = await SoundboardDriver.OpenAsync(app, names);
        var board = driver.AddBoard("Fun", names);
        driver.Grid.FocusTile(0);
        var scroller = driver.Find<ScrollViewer>("TileScroller");
        scroller.Offset = scroller.Offset.WithY(1200);
        SoundboardDriver.Settle();
        app.Services.Session.TryEdit(library =>
        {
            library.MoveInBoard(board, driver.Id("S0"), driver.Id("S3"));
            library.RemoveFromBoard(board, driver.Id("S40"));
        });
        SoundboardDriver.Settle();

        // The page does not jump, and there is one control for each sound, in its place.
        Assert.Equal(1200, scroller.Offset.Y);
        AssertTiles();
        scroller.Offset = default;
        SoundboardDriver.Settle();
        AssertTiles();
        Assert.Equal("S0", driver.Focused);

        void AssertTiles()
        {
            var tiles = driver.Grid.Children.Where(tile => driver.Grid.GetElementIndex(tile) >= 0 && driver.Grid.GetViewport().Intersects(tile.Bounds)).ToList();
            Assert.InRange(tiles.Count, 15, 25);
            Assert.All(tiles, tile => Assert.Equal(driver.Names[driver.Grid.GetElementIndex(tile)], AutomationProperties.GetName(tile)));
            Assert.Equal(tiles.Count, tiles.DistinctBy(AutomationProperties.GetName).Count());
        }
    }

    [AvaloniaFact]
    public async Task AScreenReaderFindsTheTilesInOrderWithTheirPlaces()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Crickets", "Quack");
        var list = SoundboardDriver.PeerOf(driver.Grid);
        Assert.Equal((AutomationControlType.List, "Sounds"), (list.GetAutomationControlType(), list.GetName()));
        Assert.Equal(["Airhorn", "Crickets", "Quack"], list.GetChildren().Select(peer => peer.GetName()));

        driver.AddBoard("Fun", "Quack", "Airhorn", "Crickets");

        var tiles = list.GetChildren();
        Assert.Equal(["Quack", "Airhorn", "Crickets"], tiles.Select(peer => peer.GetName()));
        Assert.All(tiles, peer => Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType()));
        Assert.Equal((1, 3), (AutomationProperties.GetPositionInSet(driver.Tile("Quack")), AutomationProperties.GetSizeOfSet(driver.Tile("Quack"))));
        Assert.Equal(3, AutomationProperties.GetPositionInSet(driver.Tile("Crickets")));
    }

    [AvaloniaFact]
    public async Task TheSizeOfTheTilesIsKept()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var slider = driver.Find<Slider>("TileSizeSlider");
        Assert.Equal((184, 5), (slider.Value, driver.Grid.Columns));

        slider.Value = 260;
        SoundboardDriver.Settle();
        Assert.Equal(3, driver.Grid.Columns);
        slider.Value = 120;
        SoundboardDriver.Settle();
        Assert.Equal(7, driver.Grid.Columns);

        app.Services.NavigateTo(ViewModels.AppPage.Settings);
        Assert.Equal(120, app.Settings.Current.Window.TileSize);
    }

    private static void OpenMenu(SoundboardDriver driver, string name, bool withKeyboard)
    {
        if (withKeyboard)
        {
            driver.Tile(name).Focus();
            driver.Press(Key.Apps);
        }
        else
        {
            driver.Click(driver.Tile(name), MouseButton.Right);
        }
    }

    private static VoiceInfo VoiceOf(TestApp app)
    {
        var voices = new VoiceInfo[1];
        Assert.Equal(1, app.Engine.GetVoices(voices));
        return voices[0];
    }
}
