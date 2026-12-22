using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Backups;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Core.Backups;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws the dialogs about sound packs and the backups on the Settings page. To keep the pictures, set
/// <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class PackAndBackupScreenshotTests
{
    [AvaloniaTheory]
    [InlineData("export", "dark", 1280)]
    [InlineData("export", "light", 1280)]
    [InlineData("export", "contrast", 1280)]
    [InlineData("export", "dark", 640)]
    [InlineData("export-nothing", "dark", 1280)]
    [InlineData("import", "dark", 1280)]
    [InlineData("import", "light", 640)]
    [InlineData("import-plain", "contrast", 1280)]
    [InlineData("refused", "light", 1280)]
    [InlineData("running", "dark", 1280)]
    [InlineData("running", "light", 640)]
    [InlineData("running", "contrast", 1280)]
    [InlineData("menu", "dark", 1280)]
    [InlineData("add-menu", "light", 1280)]
    [InlineData("export", PseudoLanguage.Theme, 1280)]
    [InlineData("export-nothing", PseudoLanguage.Theme, 1280)]
    [InlineData("import", PseudoLanguage.Theme, 1280)]
    [InlineData("import-plain", PseudoLanguage.Theme, 1280)]
    [InlineData("refused", PseudoLanguage.Theme, 1280)]
    [InlineData("running", PseudoLanguage.Theme, 1280)]
    [InlineData("menu", PseudoLanguage.Theme, 1280)]
    [InlineData("menu", PseudoLanguage.Theme, 640)]
    [InlineData("add-menu", PseudoLanguage.Theme, 1280)]
    [InlineData("add-menu", PseudoLanguage.Theme, 640)]
    public async Task ThePackStatesCanBeDrawn(string state, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Applause", "Air horn", "Sad trombone", "Crickets");
        app.Services.Session.TryEdit(library =>
        {
            library.SetSoundTrim(sounds[0], new() { Start = 0.1 });
            library.SetBoardSounds(library.AddBoard("Reactions").Id, sounds);
        });
        using var driver = new SoundboardDriver(app, PlayerBarTests.Themes.Named(theme), width, HeightFor(width));
        driver.Page.SelectedTab = driver.Page.Tabs[2];
        SoundboardDriver.Settle();
        var path = Path.Combine(app.Directory, "Fun.snpack");
        var isPlain = state == "import-plain";
        var details = isPlain ? new PackInfo() : new()
        {
            Name = "Reactions for game nights",
            Author = "Somebody",
            License = "CC BY 4.0",
            Description = "Short sounds for when something goes wrong, or right. Recorded in a kitchen with a few pans, a rubber duck and a patient neighbor.",
        };
        app.Names.AddRange(new[] { details.Name, details.Description }.OfType<string>());
        await (await PackExport.PrepareAsync(app.Services.Session.Library!, sounds)).WriteAsync(
            path,
            details,
            cancellationToken: TestContext.Current.CancellationToken);

        switch (state)
        {
            case "export" or "export-nothing":
                DeleteFile(app, sounds[1]);
                var export = await app.Services.Session.PrepareExportAsync(state == "export" ? sounds : [sounds[1]]);
                await DrawDialogAsync(driver.Window, PackDialogs.CreateExport(export, new("Reactions")), state, theme, width);
                break;
            case "import" or "import-plain":
                using (var pack = await SoundPack.OpenAsync(path, TestContext.Current.CancellationToken))
                {
                    await DrawDialogAsync(driver.Window, PackDialogs.CreateImport(pack), state, theme, width);
                }

                break;
            case "refused":
                await DrawDialogAsync(
                    driver.Window,
                    PackDialogs.CreateNote(Texts.Pack_ImportFailed, PackDialogs.DescribeImport(new(PackProblem.NewerVersion, ""))),
                    state,
                    theme,
                    width);
                break;
            case "running":
                app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;
                driver.Page.Packs.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(SoundPacks.IsRunning) && driver.Page.Packs.IsRunning)
                    {
                        Draw(driver.Window, state, theme, width);
                    }
                };
                await driver.Page.DropAsync([path]);
                break;
            case "menu":
                driver.Click(driver.Find<Button>("BoardMenuButton"));
                Draw(driver.Window, state, theme, width);
                break;
            case "add-menu":
                driver.Click(driver.Find<Button>("AddSoundsButton"));
                Draw(driver.Window, state, theme, width);
                break;
        }
    }

    [AvaloniaTheory]
    [InlineData("backups", "dark", 1280)]
    [InlineData("backups", "light", 1280)]
    [InlineData("backups", "contrast", 1280)]
    [InlineData("backups", "dark", 640)]
    [InlineData("no-backups", "dark", 1280)]
    [InlineData("restore", "dark", 1280)]
    [InlineData("restore", "light", 640)]
    [InlineData("restore", "contrast", 1280)]
    [InlineData("restored", "dark", 1280)]
    [InlineData("not-restored", "light", 640)]
    [InlineData("backups", PseudoLanguage.Theme, 1280)]
    [InlineData("no-backups", PseudoLanguage.Theme, 1280)]
    [InlineData("restore", PseudoLanguage.Theme, 1280)]
    [InlineData("restored", PseudoLanguage.Theme, 1280)]
    [InlineData("not-restored", PseudoLanguage.Theme, 1280)]
    public async Task TheBackupStatesCanBeDrawn(string state, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var first = new TestApp();
        await first.StartAsync();
        await first.AddSoundsAsync("Applause", "Air horn", "Sad trombone");
        first.Quit();
        if (state != "no-backups")
        {
            MakeBackups(first.Services.Paths.LibraryDirectory, first.Services.Paths.SettingsFilePath);
        }

        using var app = new TestApp(directory: first.Directory, backupReport: state switch
        {
            "restored" => new(RestoreOutcome.Restored, BackupParts.Library | BackupParts.Settings),
            "not-restored" => new(RestoreOutcome.Failed, BackupParts.Library),
            _ => null,
        });
        await app.StartAsync();
        app.Services.Session.TryEdit(library => library.RemoveSounds([library.Snapshot.Sounds[0].Id]));
        var window = app.ShowWindow(PlayerBarTests.Themes.Named(theme));
        (window.Width, window.Height) = (width, HeightFor(width));
        SoundboardDriver.Settle();
        if (state is "restored" or "not-restored")
        {
            Draw(window, state, theme, width);
            window.Close();
            return;
        }

        app.Services.NavigateTo(AppPage.Settings);
        SoundboardDriver.Settle();
        var card = window.GetVisualDescendants().OfType<BackupsCard>().Single();
        var backups = (BackupsCardViewModel)card.DataContext!;
        await TestApp.WaitUntilAsync(() => backups.HasBackups || backups.Message is not null);
        backups.Selected = backups.HasBackups ? backups.Backups[0] : null;
        SoundboardDriver.Settle();
        card.BringIntoView();
        SoundboardDriver.Settle();
        if (state == "restore")
        {
            await DrawDialogAsync(window, new RestoreForm(backups.Selected!).CreateDialog(), state, theme, width);
        }
        else
        {
            Draw(window, state, theme, width);
        }

        window.Close();
    }

    private static int HeightFor(int width) => width == 640 ? 480 : 800;

    private static void DeleteFile(TestApp app, SoundId id)
    {
        Assert.True(app.Services.Session.Snapshot.TryGetSound(id, out var sound));
        File.Delete(Path.Combine(app.Services.Paths.LibraryDirectory, "Media", sound.Media!.FileName));
        app.Services.Session.Library!.CheckMedia(id);
    }

    // A few days, a new version and a restore.
    private static void MakeBackups(string library, string settings)
    {
        var clock = new Clock { Now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero) };
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        for (var i = 0; i < 6; i++)
        {
            File.WriteAllText(settings, string.Create(CultureInfo.InvariantCulture, $$"""{ "day": {{i}} }"""));
            new BackupStore(library, settings, clock).RunAtStart(i < 3 ? "1.0.0" : "1.1.0");
            clock.Now += TimeSpan.FromHours(25.2);
        }

        var store = new BackupStore(library, settings, clock);
        Assert.Null(store.RequestRestore(store.List()[2], BackupParts.Library));
        Assert.Equal(RestoreOutcome.Restored, store.RunAtStart("1.1.0").Restore);
    }

    private static async Task DrawDialogAsync(MainWindow window, FAContentDialog dialog, string state, string theme, int width)
    {
        var showing = new WindowDialogs(() => window).ShowAsync(dialog);
        SoundboardDriver.Settle();
        Draw(window, state, theme, width);

        // What does not fit can be scrolled to.
        if (width == 640 && dialog.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(viewer => viewer.Extent.Height > viewer.Viewport.Height + 1 && viewer.FindAncestorOfType<TextBox>() is null) is { } scroller)
        {
            scroller.ScrollToEnd();
            Draw(window, state + "-end", theme, width);
        }

        dialog.Hide();
        SoundboardDriver.Settle();
        await showing;
    }

    private static void Draw(MainWindow window, string state, string theme, int width)
    {
        using var picture = TestApp.Capture(window);
        Assert.Equal(width, picture.PixelSize.Width);
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"m4c-{state}-{theme}-{width}.png"), new PngBitmapEncoderOptions());
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
