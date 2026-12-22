using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Soundboard;
using SoundNation.Core.Library;
using SoundNation.Core.Packs;

namespace SoundNation.App.Tests;

/// <summary>
/// Exporting and importing sound packs on the soundboard.
/// </summary>
public class SoundPackPageTests
{
    private const string ExportTitle = "Export as a sound pack";
    private const string ImportTitle = "Import a sound pack";

    [AvaloniaFact]
    public async Task TheStarterSoundsAreAddedWithOneClickAndWithoutAQuestion()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);

        driver.Click(driver.Find<Button>("StarterAction"));
        await TestApp.WaitUntilAsync(() => driver.TabNames.Contains("Starter sounds") && !driver.Page.Packs.IsRunning);

        Assert.Empty(app.Dialogs.Shown);
        Assert.Equal(13, driver.Names.Length);
        Assert.Equal("Starter sounds", driver.Page.OpenTab.Name);
        Assert.False(driver.Page.OffersStarterSounds);
        Assert.All(driver.Snapshot.Sounds, sound =>
        {
            Assert.NotNull(sound.Emoji);
            Assert.NotNull(sound.Color);
            Assert.InRange(sound.Analysis!.Duration.TotalSeconds, 0.3, 8);
        });
    }

    [AvaloniaFact]
    public async Task ABoardGoesIntoAPackAndComesBackAsANewBoardOnAnotherPc()
    {
        using var folder = new TemporaryDirectory();
        var path = Path.Combine(folder.Path, "Fun.snpack");
        using (var app = new TestApp())
        {
            using var driver = await SoundboardDriver.OpenAsync(app, "A", "B", "C");
            driver.AddBoard("Fun", "C", "A");
            app.Services.Session.TryEdit(library =>
            {
                library.SetSoundTrim(driver.Id("C"), new() { Start = 0.05 });
                library.SetSoundFavorite(driver.Id("C"), true);
            });
            var suggested = "";
            driver.Page.Packs.PickTarget = name =>
            {
                suggested = name;
                return Task.FromResult<string?>(path);
            };
            List<string> texts = [];
            app.Dialogs.OnShow = dialog =>
            {
                texts = TextsIn(dialog);
                Field(dialog, "Made by (optional)").Text = "Somebody";
                return FAContentDialogResult.Primary;
            };

            driver.Click(driver.Find<Button>("BoardMenuButton"));
            driver.Choose("Export as a pack...");
            await TestApp.WaitUntilAsync(() => app.Services.Notices.Text is not null);

            Assert.Equal([ExportTitle], app.Dialogs.Shown);
            Assert.Equal("Fun.snpack", suggested);
            Assert.Contains(texts, text => text.StartsWith("2 sounds, ", StringComparison.Ordinal));
            Assert.Contains(texts, text => text.StartsWith("1 sound is trimmed.", StringComparison.Ordinal));
            Assert.DoesNotContain(texts, text => text.StartsWith("Not in the pack", StringComparison.Ordinal));
            Assert.Equal("Fun.snpack was saved.", app.Services.Notices.Text);
            Assert.False(driver.Page.Packs.IsRunning);
            Assert.Equal([path], Directory.GetFileSystemEntries(folder.Path));
        }

        using (var app = new TestApp())
        {
            using var driver = await SoundboardDriver.OpenAsync(app, "Mine");
            List<string> texts = [];
            app.Dialogs.OnShow = dialog =>
            {
                texts = TextsIn(dialog);
                return FAContentDialogResult.Primary;
            };

            await driver.Page.DropAsync([path]);
            SoundboardDriver.Settle();

            Assert.Equal([ImportTitle], app.Dialogs.Shown);
            Assert.Contains("Fun", texts);
            Assert.Contains("Made by: Somebody", texts);
            Assert.Equal(["All sounds", "Favorites", "Fun"], driver.TabNames);
            Assert.Equal("Fun", driver.Page.SelectedTab?.Name);
            Assert.Equal(["C", "A"], driver.Names);
            Assert.Equal(3, driver.Snapshot.Sounds.Length);
            var sound = driver.Model("C").Sound;
            Assert.Equal(0.05, sound.Trim?.Start);
            Assert.NotEqual(true, sound.IsFavorite);
        }
    }

    [AvaloniaFact]
    public async Task APackIsPickedInTheMenuAndNothingHappensIfTheUserDeclines()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A");
        var path = await SavePackAsync(app, "A pack", "A");
        var before = driver.Snapshot;
        List<SoundPick> picks = [];
        driver.Page.Pick = pick =>
        {
            picks.Add(pick);
            return Task.FromResult<IReadOnlyList<string>>([path]);
        };

        driver.Click(driver.Find<Button>("BoardMenuButton"));
        driver.Choose("Import a pack...");
        await TestApp.WaitUntilAsync(() => app.Dialogs.Shown.Count == 1);
        driver.Click(driver.Find<Button>("AddSoundsButton"));
        driver.Choose("Import a pack...");
        await TestApp.WaitUntilAsync(() => app.Dialogs.Shown.Count == 2);
        SoundboardDriver.Settle();

        Assert.Equal([SoundPick.Pack, SoundPick.Pack], picks);
        Assert.Same(before, driver.Snapshot);

        // The pack is not held open any more.
        File.Delete(path);
    }

    [AvaloniaFact]
    public async Task PacksAndFilesCanBeDroppedTogether()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A");
        var path = await SavePackAsync(app, "First", "A");
        app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;

        await driver.Page.DropAsync([path, .. driver.CreateFiles("New"), path]);
        SoundboardDriver.Settle();

        Assert.Equal([ImportTitle, ImportTitle], app.Dialogs.Shown);
        Assert.Equal(["All sounds", "Favorites", "First", "First"], driver.TabNames);
        Assert.Equal(["A", "A", "A", "New"], driver.Snapshot.Sounds.Select(sound => sound.Name).Order());
    }

    [AvaloniaFact]
    public async Task AFileThatIsNoPackIsRefusedInWords()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A");
        var path = Path.Combine(app.Directory, "holiday.snpack");
        await File.WriteAllTextAsync(path, "This is a letter.", TestContext.Current.CancellationToken);
        var before = driver.Snapshot;
        List<string> texts = [];
        app.Dialogs.OnShow = dialog =>
        {
            texts = TextsIn(dialog);
            return FAContentDialogResult.None;
        };

        await driver.Page.DropAsync([path]);
        Assert.Equal(["This file is not a sound pack."], texts);

        await driver.Page.DropAsync([Path.Combine(app.Directory, "gone.snpack")]);
        Assert.StartsWith("The file could not be read", Assert.Single(texts), StringComparison.Ordinal);

        Assert.Equal(["The pack was not imported", "The pack was not imported"], app.Dialogs.Shown);
        Assert.Same(before, driver.Snapshot);
        Assert.False(driver.Page.Packs.IsRunning);
        Assert.DoesNotContain(app.LogLines, line => line.Contains("holiday", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task CancelLeavesNothing()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A", "B");
        var pack = await SavePackAsync(app, "Pack", "A", "B");
        var before = driver.Snapshot;
        var media = MediaFiles(app);
        app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;

        // As soon as there is something to press.
        var packs = driver.Page.Packs;
        packs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SoundPacks.IsRunning) && packs.IsRunning)
            {
                SoundboardDriver.Settle();
                Assert.True(driver.Find<Border>("PackStrip").IsVisible);
                driver.Click(driver.Find<Button>("CancelPackButton"));
            }
        };

        await driver.Page.DropAsync([pack]);
        Assert.Same(before, driver.Snapshot);
        Assert.Equal(media, MediaFiles(app));

        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(app.Directory, "target")).FullName, "x.snpack");
        packs.PickTarget = _ => Task.FromResult<string?>(target);
        await driver.Page.ExportAsync(driver.Page.Tabs[0]);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(target)!));

        SoundboardDriver.Settle();
        Assert.False(driver.Find<Border>("PackStrip").IsVisible);
        Assert.Null(app.Services.Notices.Text);
        Assert.Equal([ImportTitle, ExportTitle], app.Dialogs.Shown);
    }

    [AvaloniaFact]
    public async Task SoundsWithoutTheirFileAreNamedAndLeftOut()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Lost");
        driver.LoseFiles();
        List<string> texts = [];
        FAContentDialog? shown = null;
        app.Dialogs.OnShow = dialog =>
        {
            (shown, texts) = (dialog, TextsIn(dialog));
            return FAContentDialogResult.None;
        };

        await driver.Page.ExportAsync(driver.Page.Tabs[0]);
        Assert.Null(shown!.PrimaryButtonText);
        Assert.Contains("None of these sounds can be played, so there is nothing to put into a pack.", texts);
        Assert.Contains("Not in the pack, because its file is missing or cannot be played: Lost", texts);

        await app.AddSoundsAsync("Here");
        await driver.Page.ExportAsync(driver.Page.Tabs[0]);
        Assert.NotNull(shown.PrimaryButtonText);
        Assert.Contains("Not in the pack, because its file is missing or cannot be played: Lost", texts);
        Assert.Contains(texts, text => text.StartsWith("1 sound, ", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task AnEmptyTabHasNothingToExport()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A");
        driver.AddBoard("Empty");

        driver.Click(driver.Find<Button>("BoardMenuButton"));

        Assert.False(driver.MenuItemNamed("Export as a pack...").IsEnabled);
        Assert.True(driver.MenuItemNamed("Import a pack...").IsEnabled);
    }

    [AvaloniaFact]
    public async Task TheUserWhoWentOnToAnotherTabIsNotTakenAwayFromIt()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "A");
        var path = await SavePackAsync(app, "Late", "A");
        app.Dialogs.OnShow = _ =>
        {
            driver.Page.SelectedTab = driver.Page.Tabs[1];
            return FAContentDialogResult.Primary;
        };

        await driver.Page.DropAsync([path]);

        Assert.Equal("Favorites", driver.Page.SelectedTab?.Name);
        Assert.Equal("The board Late was added.", app.Services.Notices.Text);
        app.Services.Notices.ActCommand.Execute(null);
        Assert.Equal("Late", driver.Page.SelectedTab?.Name);
    }

    [AvaloniaFact]
    public async Task QuittingDuringAnExportDoesNotWaitForIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("A", "B");
        var export = await app.Services.Session.PrepareExportAsync(sounds);

        _ = app.Services.Session.ExportAsync(export, Path.Combine(app.Directory, "x.snpack"), new() { Name = "x" }, cancellationToken: TestContext.Current.CancellationToken);
        app.Quit();

        Assert.DoesNotContain(app.LogLines, line => line.Contains("the sound library", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task QuittingDuringAnImportLeavesAllOfThePackOrNothing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        await app.AddSoundsAsync("A", "B");
        var path = await SavePackAsync(app, "Pack", "A", "B");
        using var pack = await SoundPack.OpenAsync(path, TestContext.Current.CancellationToken);

        var import = app.Services.Session.ImportPackAsync(pack);
        app.Quit();

        await using var library = await SoundLibrary.OpenAsync(app.Services.Paths.LibraryDirectory, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains((library.Snapshot.Sounds.Length, library.Snapshot.Boards.Length), new[] { (2, 0), (4, 1) });
        await Task.WhenAny(import);
    }

    [Theory]
    [InlineData("Fun", "Fun.snpack")]
    [InlineData("What? No: 1/2", "What  No  1 2.snpack")]
    [InlineData("...", "Sounds.snpack")]
    [InlineData("Dr. No.", "Dr. No.snpack")]
    public void APackNameMakesAFileName(string name, string expected) => Assert.Equal(expected, SoundPacks.SuggestFileName(name));

    private static async Task<string> SavePackAsync(TestApp app, string name, params string[] sounds)
    {
        var path = Path.Combine(app.Directory, name + ".snpack");
        var session = app.Services.Session;
        var export = await session.PrepareExportAsync([.. sounds.Select(sound => session.Snapshot.Sounds.First(other => other.Name == sound).Id)]);
        await session.ExportAsync(export, path, new() { Name = name });
        return path;
    }

    // Only what is in the folders: the library saves itself, beside them, a moment after a change.
    private static string[] MediaFiles(TestApp app) =>
        [.. Directory.EnumerateDirectories(app.Services.Paths.LibraryDirectory).SelectMany(Directory.EnumerateFiles).Order()];

    private static List<string> TextsIn(FAContentDialog dialog) =>
        [.. ((ILogical)dialog.Content!).GetSelfAndLogicalDescendants().OfType<TextBlock>().Select(text => text.Text ?? "")];

    private static TextBox Field(FAContentDialog dialog, string name) =>
        ((ILogical)dialog.Content!).GetSelfAndLogicalDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == name);
}
