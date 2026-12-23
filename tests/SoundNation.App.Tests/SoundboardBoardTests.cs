using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.App.ViewModels;
using SoundNation.App.Views.Pages;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Tests;

/// <summary>
/// The boards and their tabs, the search, adding files, and putting sounds in order.
/// </summary>
public sealed class SoundboardBoardTests
{
    [AvaloniaFact]
    public async Task ABoardIsAddedRenamedMovedAndDeleted()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var name = "Music";
        app.Dialogs.OnShow = dialog =>
        {
            ((TextBox)dialog.Content!).Text = name;
            return FAContentDialogResult.Primary;
        };

        driver.Click(driver.Find<Button>("AddBoardButton"));
        Assert.Equal(["All sounds", "Favorites", "Music"], driver.TabNames);
        Assert.Equal("Music", driver.Page.SelectedTab!.Name);
        Assert.True(driver.Tab("Music").IsSelected);
        Assert.Equal("This board is empty.", driver.Find<TextBlock>("MessageText").Text);

        name = "Effects";
        driver.Click(driver.Find<Button>("AddBoardButton"));

        name = "Songs";
        driver.Click(driver.Tab("Music"), MouseButton.Right);
        driver.Choose("Rename board...");
        Assert.Equal(["All sounds", "Favorites", "Songs", "Effects"], driver.TabNames);
        Assert.NotNull(driver.Tab("Songs"));

        driver.Click(driver.Tab("Songs"), MouseButton.Right);
        Assert.False(driver.MenuItemNamed("Move left").IsEnabled);
        driver.Choose("Move right");
        Assert.Equal(["All sounds", "Favorites", "Effects", "Songs"], driver.TabNames);

        // The open tab stays open when it is moved, and its neighbour opens when it is deleted.
        Assert.Equal("Effects", driver.Page.SelectedTab!.Name);
        Assert.True(driver.Tab("Effects").IsSelected);
        app.Dialogs.Confirms = true;
        driver.Click(driver.Find<Button>("BoardMenuButton"));
        driver.Choose("Delete board...");
        Assert.Equal(["All sounds", "Favorites", "Songs"], driver.TabNames);
        Assert.True(driver.Tab("Songs").IsSelected);
        Assert.Single(driver.Snapshot.Sounds);
    }

    [AvaloniaFact]
    public async Task TheKeyboardSwitchesMovesRenamesAndDeletesTabs()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        driver.AddBoard("One", "Airhorn");
        driver.AddBoard("Two");
        driver.Tab("Two").Focus();

        driver.Press(Key.Left);
        Assert.Equal(("One", "One"), (driver.Page.SelectedTab!.Name, driver.Focused));

        driver.Press(Key.Right, RawInputModifiers.Alt);
        Assert.Equal(["All sounds", "Favorites", "Two", "One"], driver.TabNames);
        Assert.Equal(("One", "One"), (driver.Page.SelectedTab!.Name, driver.Focused));
        Assert.True(driver.Tab("One").IsSelected);
        driver.Press(Key.Right, RawInputModifiers.Alt);
        Assert.Equal(["All sounds", "Favorites", "Two", "One"], driver.TabNames);

        driver.Press(Key.F2);
        Assert.Equal("Rename board", app.Dialogs.Shown[^1]);

        app.Dialogs.Confirms = true;
        driver.Press(Key.Delete);
        Assert.Equal(["All sounds", "Favorites", "Two"], driver.TabNames);

        // The first two are always there.
        driver.Press(Key.Left);
        var shown = app.Dialogs.Shown.Count;
        driver.Press(Key.Delete);
        driver.Press(Key.F2);
        Assert.Equal(shown, app.Dialogs.Shown.Count);
        driver.Press(Key.Apps);
        Assert.False(driver.MenuItemNamed("Delete board...").IsEnabled);
    }

    [AvaloniaFact]
    public async Task TheLastTabIsOpenAgainAfterARestart()
    {
        using var app = new TestApp();
        using (var driver = await SoundboardDriver.OpenAsync(app, "Airhorn"))
        {
            driver.AddBoard("One", "Airhorn");
            driver.Click(driver.Tab("Favorites"));
            driver.Click(driver.Tab("One"));
            Assert.Equal(driver.Snapshot.Boards[0].Id.ToString(), app.Settings.Current.Window.LastBoard);
        }

        app.Quit();
        using var again = new TestApp(store: app.Store, directory: app.Directory);
        using var second = new SoundboardDriver(again);
        Assert.Equal("All sounds", second.Page.SelectedTab!.Name);
        await again.StartAsync();
        SoundboardDriver.Settle();
        Assert.Equal("One", second.Page.SelectedTab!.Name);
        Assert.True(second.Tab("One").IsSelected);
        Assert.Equal(["Airhorn"], second.Names);
    }

    [AvaloniaFact]
    public async Task AProfileOpensItsBoardAndLeavesASearchAlone()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn", "Drum");
        var board = driver.AddBoard("One", "Airhorn");
        driver.Click(driver.Tab("Favorites"));
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Board, isOwn: true);
        profiles.Choose(id);
        driver.Click(driver.Tab("One"));

        profiles.Choose(null);
        SoundboardDriver.Settle();
        Assert.True(driver.Tab("Favorites").IsSelected);
        Assert.Empty(driver.Names);

        driver.Page.SearchText = "drum";
        profiles.Choose(id);
        SoundboardDriver.Settle();
        Assert.Equal("drum", driver.Page.SearchText);
        Assert.Equal(["Drum"], driver.Names);
        Assert.Null(driver.Page.SelectedTab);
        driver.Page.SearchText = "";
        SoundboardDriver.Settle();
        Assert.True(driver.Tab("One").IsSelected);
        Assert.Equal(["Airhorn"], driver.Names);

        // While another page shows.
        app.Services.NavigateTo(AppPage.Settings);
        profiles.Choose(null);
        app.Services.NavigateTo(AppPage.Soundboard);
        SoundboardDriver.Settle();
        Assert.Equal("Favorites", driver.Page.SelectedTab!.Name);

        // One that was deleted since leaves the open one open.
        driver.Library.RemoveBoard(board);
        SoundboardDriver.Settle();
        profiles.Choose(id);
        SoundboardDriver.Settle();
        Assert.Equal("Favorites", driver.Page.SelectedTab!.Name);
    }

    [AvaloniaFact]
    public async Task SearchFindsInAllSoundsWhileTyping()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Café music", "Air horn", "Airport music");
        driver.AddBoard("Fun", "Air horn");

        driver.Press(Key.F, RawInputModifiers.Control);
        Assert.Equal("Search sounds", driver.Focused);
        driver.Window.KeyTextInput("cafe");
        SoundboardDriver.Settle();
        Assert.Equal(["Café music"], driver.Names);
        Assert.Equal("1 sound", driver.Find<TextBlock>("SearchResultText").Text);
        Assert.Null(driver.Page.SelectedTab);
        Assert.DoesNotContain(driver.Page.Tabs, tab => driver.Tab(tab.Name).IsSelected);

        // Sounds cannot be put in order here.
        driver.Page.SearchText = "MUSIC air";
        SoundboardDriver.Settle();
        Assert.Equal(["Airport music"], driver.Names);
        driver.Press(Key.Down);
        Assert.Equal("Airport music", driver.Focused);
        driver.Press(Key.Right, RawInputModifiers.Alt);
        Assert.NotNull(app.Services.Notices.Text);

        driver.Page.SearchText = "kazoo";
        SoundboardDriver.Settle();
        Assert.Equal("No sound is called “kazoo”.", driver.Find<TextBlock>("MessageText").Text);

        // Back to the board that was open.
        driver.Find<TextBox>("SearchBox").Focus();
        driver.Press(Key.Escape);
        Assert.Equal("", driver.Page.SearchText);
        Assert.Equal(["Air horn"], driver.Names);
        Assert.True(driver.Tab("Fun").IsSelected);

        // Opening any tab ends the search, also the one that was open.
        driver.Page.SearchText = "music";
        SoundboardDriver.Settle();
        driver.Click(driver.Tab("Fun"));
        Assert.Equal(("", true), (driver.Page.SearchText, driver.Tab("Fun").IsSelected));
    }

    [Theory]
    [InlineData("Café del Mar", "cafe", true)]
    [InlineData("Cafe del Mar", "CAFÉ mar", true)]
    [InlineData("Cafe del Mar", "mar caf", true)]
    [InlineData("Cafe del Mar", "cafe sol", false)]
    [InlineData("Übergang", "uber", true)]
    [InlineData("Airhorn", "  ", true)]
    public void EveryWordHasToBeInTheName(string name, string text, bool matches) =>
        Assert.Equal(matches, SoundSearch.Matches(name, SoundSearch.WordsOf(text)));

    [AvaloniaFact]
    public async Task FilesAndFoldersThatAreDroppedGoToTheOpenBoard()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var board = driver.AddBoard("Fun");
        var file = driver.CreateFiles("Crickets")[0];
        var folder = Path.GetDirectoryName(driver.CreateFiles("Quack", "Moo")[0])!;

        // Anywhere in the window.
        var data = await DataOf(driver, [file], [folder]);
        var point = new Point(60, 300);
        driver.Window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        driver.Window.DragDrop(point, RawDragEventType.DragOver, data, DragDropEffects.Copy);
        SoundboardDriver.Settle();
        Assert.True(driver.Find<Border>("DropOverlay").IsVisible);
        Assert.Equal("Drop to add to Fun", driver.Find<TextBlock>("DropText").Text);

        driver.Window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy);
        Assert.False(driver.Find<Border>("DropOverlay").IsVisible);
        await TestApp.WaitUntilAsync(() => !driver.Page.Import.IsRunning && driver.Names.Length == 3);

        Assert.Equal(["Crickets", "Moo", "Quack"], driver.SoundsOn(board).Order());
        Assert.Empty(app.Dialogs.Shown);
        Assert.Null(app.Services.Notices.Text);

        driver.Window.DragDrop(point, RawDragEventType.DragOver, data, DragDropEffects.Copy);
        driver.Window.DragDrop(point, RawDragEventType.DragLeave, data, DragDropEffects.Copy);
        Assert.False(driver.Find<Border>("DropOverlay").IsVisible);
    }

    // As from a web page.
    [AvaloniaFact]
    public async Task ADropWithoutAFileSaysWhatToDoInstead()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        using var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText("https://example.com/airhorn.mp3"));

        driver.Window.DragDrop(new(600, 400), RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        driver.Window.DragDrop(new(600, 400), RawDragEventType.Drop, data, DragDropEffects.Copy);
        SoundboardDriver.Settle();

        Assert.Equal("Save the sound to your PC first, then add it.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task FilesAddedToTheFavoritesAreFavorites()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        driver.Click(driver.Tab("Favorites"));
        var files = driver.CreateFiles("Crickets");
        driver.Page.Pick = pick => Task.FromResult<IReadOnlyList<string>>(pick == SoundPick.Files ? files : []);

        driver.Click(driver.Find<Button>("AddSoundsButton"));
        driver.Choose("Files...");
        await TestApp.WaitUntilAsync(() => driver.Names.Length == 1);

        Assert.True(driver.Model("Crickets").IsFavorite);
    }

    [AvaloniaFact]
    public async Task TheEndOfAnImportOnlySaysWhatWasNotAdded()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        var files = driver.CreateFiles("Crickets", "Broken");
        await File.WriteAllTextAsync(files[1], "This is no sound.", TestContext.Current.CancellationToken);
        FAContentDialog? summary = null;
        app.Dialogs.OnShow = dialog =>
        {
            summary = dialog;
            return FAContentDialogResult.None;
        };

        await driver.Page.DropAsync(files);
        Assert.Equal("1 file was not added", summary!.Title);
        var content = (StackPanel)summary.Content!;
        Assert.Equal("1 sound was added.", ((TextBlock)content.Children[0]).Text);
        var line = Assert.IsType<string>(Assert.Single((IEnumerable<object>)((ListBox)content.Children[1]).ItemsSource!));
        Assert.StartsWith("Broken.wav: ", line, StringComparison.Ordinal);

        // What was there already was not added.
        await driver.Page.DropAsync(files);
        Assert.Equal("You had 1 of these sounds already.", ((TextBlock)((StackPanel)summary.Content!).Children[0]).Text);

        summary = null;
        await driver.Page.DropAsync([files[0]]);
        Assert.Null(summary);
        Assert.Equal("You have this sound already.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public void TheSummarySaysWhenThereWereMoreFilesThanCanBeAddedAtOnce()
    {
        var results = Enumerable.Repeat(new SoundImportResult("a.wav", SoundImportOutcome.Added), 5000).ToList();

        var dialog = SoundImport.CreateSummary(new(results, HasMoreFiles: true), []);

        Assert.Equal("Some files are left", dialog.Title);
        var text = ((TextBlock)Assert.Single(((StackPanel)dialog.Content!).Children)).Text!;
        Assert.Contains("There were more files", text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AnImportShowsItsProgressAndCanBeCancelledWhileSoundsPlay()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var files = driver.CreateFiles([.. Enumerable.Range(0, 1000).Select(i => $"S{i}")]);

        var import = driver.Page.DropAsync(files);
        await TestApp.WaitUntilAsync(() => driver.Page.Import.Completed > 0);
        SoundboardDriver.Settle();
        Assert.True(driver.Find<Border>("ImportStrip").IsVisible);
        Assert.EndsWith("of 1000", driver.Find<TextBlock>("ImportText").Text, StringComparison.Ordinal);

        driver.Click(driver.Tile("Airhorn"));
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        SoundboardDriver.Invoke(driver.Find<Button>("CancelImportButton"));
        await import;
        SoundboardDriver.Settle();
        Assert.False(driver.Find<Border>("ImportStrip").IsVisible);
        Assert.InRange(driver.Names.Length, 2, 1000);
        Assert.Empty(app.Dialogs.Shown);
    }

    [Fact]
    public void ThePickerOffersOnlyWhatTheLibraryTakes() =>
        Assert.All(SoundboardPage.FilePatterns, pattern => Assert.True(MediaFormats.IsSupported(pattern[1..]), pattern));

    [AvaloniaFact]
    public async Task DraggingPutsASoundInAnotherPlaceOnItsBoard()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A", "B", "C", "D", "E", "F", "G");
        var board = driver.AddBoard("Fun", "A", "B", "C", "D", "E", "F", "G");

        // To the left half of a tile, so before it.
        var target = driver.PointOn(driver.Tile("D"), 0.2);
        driver.Drag(driver.Tile("A"), target);
        var mark = driver.Find<Border>("InsertionMark");
        Assert.True(mark.IsVisible);
        Assert.Equal(driver.PointOn(driver.Tile("D"), 0, 0).X - 6, driver.PointOn(mark, 0.5, 0).X, 1.0);
        Assert.True(driver.Model("A").IsDragged);
        driver.Drop(target);
        Assert.Equal(["B", "C", "A", "D", "E", "F", "G"], driver.SoundsOn(board));
        Assert.Equal(driver.Names, driver.SoundsOn(board));
        Assert.False(driver.Model("A").IsDragged);
        Assert.DoesNotContain(driver.View.GetVisualDescendants().OfType<Border>(), border => border.Name == "InsertionMark");

        // To the right half of the last one.
        target = driver.PointOn(driver.Tile("G"), 0.8);
        driver.Drag(driver.Tile("B"), target);
        driver.Drop(target);
        Assert.Equal(["C", "A", "D", "E", "F", "G", "B"], driver.SoundsOn(board));

        // Behind the end of the first row the mark stays in that row.
        target = driver.PointOn(driver.Tile("F"), 0.9);
        driver.Drag(driver.Tile("C"), target);
        Assert.Equal(driver.PointOn(driver.Tile("F"), 0.5, 0).Y, driver.PointOn(driver.Find<Border>("InsertionMark"), 0.5, 0).Y, 1.0);
        driver.Drop(target);
        Assert.Equal(["A", "D", "E", "F", "C", "G", "B"], driver.SoundsOn(board));

        // None of this was a click.
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task ADragIsCancelledWithEscapeAndAShakyClickIsNone()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A", "B", "C");
        var board = driver.AddBoard("Fun", "A", "B", "C");
        var target = driver.PointOn(driver.Tile("C"), 0.9);

        driver.Drag(driver.Tile("A"), target);
        driver.Press(Key.Escape);
        Assert.False(driver.Model("A").IsDragged);
        driver.Drop(target);
        Assert.Equal(["A", "B", "C"], driver.SoundsOn(board));
        Assert.Equal(0, app.Engine.ActiveVoiceCount);

        var near = driver.PointOn(driver.Tile("A")) + new Point(3, 2);
        driver.Drag(driver.Tile("A"), near);
        driver.Drop(near);
        Assert.Equal(1, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task DraggingOntoATabAddsTheSoundThere()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A", "B");
        var board = driver.AddBoard("Fun", "A");
        driver.Click(driver.Tab("All sounds"));

        // All sounds have no order of their own.
        driver.Drag(driver.Tile("B"), driver.PointOn(driver.Tile("A"), 0.1), driver.PointOn(driver.Tab("Fun")));
        Assert.False(driver.Find<Border>("InsertionMark").IsVisible);
        Assert.True(driver.Page.Tabs[2].IsDropTarget);
        driver.Drop(driver.PointOn(driver.Tab("Fun")));
        Assert.Equal(["A", "B"], driver.SoundsOn(board));
        Assert.False(driver.Page.Tabs[2].IsDropTarget);

        // It is there already.
        driver.Drag(driver.Tile("B"), driver.PointOn(driver.Tab("Fun")));
        Assert.False(driver.Page.Tabs[2].IsDropTarget);
        driver.Drop(driver.PointOn(driver.Tab("Fun")));

        driver.Drag(driver.Tile("B"), driver.PointOn(driver.Tab("Favorites")));
        driver.Drop(driver.PointOn(driver.Tab("Favorites")));
        Assert.True(driver.Model("B").IsFavorite);
        Assert.Equal(["A", "B"], driver.Names);
    }

    [AvaloniaFact]
    public async Task DraggingToTheEdgeScrolls()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, [.. Enumerable.Range(0, 40).Select(i => $"S{i}")]);
        var board = driver.AddBoard("Fun", [.. Enumerable.Range(0, 40).Select(i => $"S{i}")]);
        var scroller = driver.Find<ScrollViewer>("TileScroller");
        var edge = driver.PointOn(scroller, 0.05, 0.99);

        driver.Drag(driver.Tile("S1"), edge);
        await TestApp.WaitUntilAsync(() => scroller.Offset.Y >= scroller.Extent.Height - scroller.Viewport.Height - 1);
        SoundboardDriver.Settle();
        driver.Drop(edge);

        // Before the first tile of the last row.
        Assert.Equal("S1", driver.SoundsOn(board)[34]);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task AltWithTheArrowsMovesASoundAndKeepsTheFocusOnIt()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A", "B", "C", "D", "E", "F", "G");
        var board = driver.AddBoard("Fun", "A", "B", "C", "D", "E", "F", "G");
        driver.Grid.FocusTile(1);

        foreach (var (key, order) in new[]
        {
            (Key.Right, "ACBDEFG"), (Key.Left, "ABCDEFG"), (Key.Down, "ACDEFGB"), (Key.Down, "ACDEFGB"), (Key.Up, "ABCDEFG"),
            (Key.Left, "BACDEFG"), (Key.Left, "BACDEFG"),
        })
        {
            driver.Press(key, RawInputModifiers.Alt);
            Assert.Equal(order, string.Concat(driver.SoundsOn(board)));
            Assert.Equal(order, string.Concat(driver.Names));
            Assert.Equal("B", driver.Focused);
        }
    }

    [AvaloniaFact]
    public async Task ALibraryThatCannotBeChangedPlaysButOffersNoEditing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        await app.AddSoundsAsync("Airhorn", "Crickets");
        app.Services.Session.TryEdit(library =>
        {
            var board = library.AddBoard("Fun").Id;
            library.SetBoardSounds(board, library.Snapshot.Sounds.Select(sound => sound.Id));
        });
        await app.Services.Session.Library!.FlushAsync(TestContext.Current.CancellationToken);
        using var again = new TestApp(directory: app.Directory);
        using var driver = await SoundboardDriver.OpenAsync(again);
        driver.Page.SelectedTab = driver.Page.Tabs[2];
        SoundboardDriver.Settle();
        var obstacle = again.Services.Session.EditObstacle;
        Assert.NotNull(obstacle);

        foreach (var name in new[] { "AddSoundsButton", "AddBoardButton" })
        {
            var button = driver.Find<Button>(name);
            Assert.False(button.IsEffectivelyEnabled);
            Assert.Equal(obstacle, ToolTip.GetTip(button));
            Assert.True(ToolTip.GetShowOnDisabled(button));
            Assert.Equal(obstacle, AutomationProperties.GetHelpText(button));
        }

        driver.Grid.FocusTile(0);
        driver.Press(Key.Right, RawInputModifiers.Alt);
        Assert.Equal(obstacle, again.Services.Notices.Text);
        driver.Press(Key.Delete);
        driver.Drag(driver.Tile("Airhorn"), driver.PointOn(driver.Tile("Crickets"), 0.9));
        Assert.False(driver.Model("Airhorn").IsDragged);
        driver.Drop(new(5, 5));
        Assert.Equal(["Airhorn", "Crickets"], driver.Names);

        driver.Click(driver.Tile("Airhorn"), MouseButton.Right);
        Assert.True(driver.MenuItemNamed("Play").IsEnabled);
        Assert.False(driver.MenuItemNamed("Edit...").IsEnabled);
        Assert.Equal(obstacle, ToolTip.GetTip(driver.MenuItemNamed("Edit...")));
        driver.Press(Key.Escape);

        await again.Services.Session.Cache!.PreloadAsync([driver.Id("Airhorn")]);
        driver.Click(driver.Tile("Airhorn"));
        Assert.Equal(1, again.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task AFailureToOpenCanBeTriedAgainFromThePage()
    {
        using var app = new TestApp();
        Directory.CreateDirectory(app.Services.Paths.LibraryDirectory);
        var held = new FileStream(Path.Combine(app.Services.Paths.LibraryDirectory, "library.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var driver = await SoundboardDriver.OpenAsync(app);
        Assert.Equal(app.Services.Session.Failure, driver.Find<TextBlock>("MessageText").Text);
        var button = driver.Find<Button>("MessageAction");
        Assert.Equal("Try again", button.Content);
        await held.DisposeAsync();
        File.Delete(held.Name);

        driver.Click(button);
        await TestApp.WaitUntilAsync(() => app.Services.Session.State == SessionState.Ready);
        SoundboardDriver.Settle();

        Assert.Equal("There are no sounds yet.", driver.Find<TextBlock>("MessageText").Text);
        Assert.Equal("Add sounds", button.Content);
    }

    [Fact]
    public void TabsBecomeNarrowerFromTheWidest()
    {
        Assert.Equal(double.PositiveInfinity, TabPanel.LimitOf([100, 200, 300], 600));
        Assert.Equal(250, TabPanel.LimitOf([300, 100, 200], 550));
        Assert.Equal(150, TabPanel.LimitOf([300, 100, 200], 400));

        // Then the row scrolls.
        Assert.Equal(116, TabPanel.LimitOf([300, 100, 200], 200));
    }

    // Done when: 5,000 sounds open in under 200 ms, and scrolling makes no more tiles than fit.
    [AvaloniaFact]
    public async Task FiveThousandSoundsOpenAndScrollQuickly()
    {
        using var first = new TestApp();
        await first.StartAsync();
        await first.AddSoundsAsync("Airhorn");
        first.Quit();
        FillLibrary(Path.Combine(first.Services.Paths.LibraryDirectory, "library.json"), 5000);
        using var app = new TestApp(directory: first.Directory);
        await app.StartAsync();
        Assert.Equal(5000, app.Services.Session.Snapshot.Sounds.Length);

        // Once before, because the first time everything has to be compiled.
        new SoundboardDriver(app).Dispose();
        using var driver = new SoundboardDriver(app);
        app.Services.NavigateTo(AppPage.Settings);
        SoundboardDriver.Settle();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        app.Services.NavigateTo(AppPage.Soundboard);
        driver.Window.UpdateLayout();
        SoundboardDriver.Settle();
        var opening = clock.ElapsedMilliseconds;

        var grid = driver.Window.GetVisualDescendants().OfType<TileGrid>().Single();
        var scroller = grid.FindAncestorOfType<ScrollViewer>()!;
        var rows = Math.Ceiling(scroller.Viewport.Height / (grid.ActualTileSize.Height + TileGrid.Gap)) + 1;
        var most = Realized();
        clock.Restart();
        for (var i = 0; i < 100; i++)
        {
            scroller.Offset += new Vector(0, 300);
            SoundboardDriver.Settle();
            most = Math.Max(most, Realized());
        }

        var scrolling = clock.ElapsedMilliseconds;
        TestContext.Current.TestOutputHelper!.WriteLine($"Opening {opening} ms, 100 steps {scrolling} ms, {most} tiles, {grid.Children.Count} controls, {rows * grid.Columns} in view");
        Assert.True(opening < 200, $"It took {opening} ms.");

        // In view, and half a page above and below.
        Assert.True(most <= 2.5 * rows * grid.Columns, $"{most} tiles.");
        Assert.True(grid.Children.Count <= 3 * rows * grid.Columns, $"{grid.Children.Count} controls.");

        grid.FocusTile(4999);
        SoundboardDriver.Settle();
        Assert.Equal("Sound 4999", driver.Focused);
        Assert.Equal(grid.GetBounds(4999).Bottom, scroller.Offset.Y + scroller.Viewport.Height, 1.0);

        // Tiles of another size, far from the first one: in other columns, and only higher.
        foreach (var (size, columns) in new[] { (260, 3), (200, 4), (204, 4) })
        {
            var firstIndex = (int)Math.Ceiling(scroller.Offset.Y / (grid.ActualTileSize.Height + TileGrid.Gap)) * grid.Columns;
            grid.TileSize = size;
            SoundboardDriver.Settle();
            Assert.Equal(columns, grid.Columns);

            // The first row in view is still the first one.
            Assert.InRange(scroller.Offset.Y - grid.GetBounds(firstIndex).Top, -1, 1);
            var visible = grid.Children.Where(tile => grid.GetElementIndex(tile) >= 0 && grid.GetViewport().Intersects(tile.Bounds)).ToList();
            Assert.InRange(visible.Count, 2 * columns, 4 * columns);
            Assert.All(visible, tile =>
            {
                var bounds = grid.GetBounds(grid.GetElementIndex(tile));
                Assert.Equal(bounds.X, tile.Bounds.X, 1.0);
                Assert.Equal(bounds.Y, tile.Bounds.Y, 1.0);
                Assert.Equal(bounds.Width, tile.Bounds.Width, 1.0);
            });
        }

        int Realized() => grid.Children.Count(child => grid.GetElementIndex(child) >= 0);
    }

    private static void FillLibrary(string file, int count)
    {
        var library = JsonNode.Parse(File.ReadAllText(file))!;
        var sounds = library["sounds"]!.AsArray();
        var pattern = sounds[0]!.DeepClone();
        sounds.Clear();
        for (var i = 0; i < count; i++)
        {
            var sound = pattern.DeepClone();
            sound["id"] = Guid.NewGuid().ToString();
            sound["name"] = $"Sound {i}";
            sounds.Add(sound);
        }

        File.WriteAllText(file, library.ToJsonString());
    }

    private static async Task<DataTransfer> DataOf(SoundboardDriver driver, string[] files, string[] folders)
    {
        var storage = driver.Window.StorageProvider;
        var data = new DataTransfer();
        foreach (var file in files)
        {
            data.Add(DataTransferItem.CreateFile(await storage.TryGetFileFromPathAsync(file)));
        }

        foreach (var folder in folders)
        {
            data.Add(DataTransferItem.CreateFile(await storage.TryGetFolderFromPathAsync(folder)));
        }

        return data;
    }
}
