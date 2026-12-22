using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Localization;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws the soundboard in the states worth looking at. To keep the pictures, set <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class SoundboardScreenshotTests
{
    // Those of the mockup, with a long name, a long word and a sound without a look of its own in between.
    private static readonly (string Name, string Color, string? Emoji)[] Sounds =
    [
        ("Applause", "blue", "\U0001F44F"),
        ("Laugh track", "yellow", "\U0001F602"),
        ("Drum roll", "blue", "\U0001F941"),
        ("Air horn", "red", "\U0001F4E3"),
        ("Crickets", "green", "\U0001F997"),
        ("Quack", "yellow", "\U0001F986"),
        ("Impact", "red", "\U0001F4A5"),
        ("Sad trombone", "blue", "\U0001F3BA"),
        ("Ding", "pink", "\U0001F514"),
        ("Popcorn", "purple", null),
        ("Celebration", "pink", "\U0001F389"),
        ("Waves on the beach with seagulls and a very distant ship", "teal", "\U0001F30A"),
        ("Goat scream", "green", "\U0001F410"),
        ("Tiny violin", "purple", "\U0001F3BB"),
        ("Liftoff", "orange", "\U0001F680"),
    ];

    [AvaloniaTheory]
    [InlineData("board", "dark")]
    [InlineData("board", "light")]
    [InlineData("board", "contrast")]
    [InlineData("narrow", "dark")]
    [InlineData("search", "dark")]
    [InlineData("search", "light")]
    [InlineData("nothing-found", "dark")]
    [InlineData("empty-library", "dark")]
    [InlineData("empty-library", "light")]
    [InlineData("empty-board", "dark")]
    [InlineData("drag", "dark")]
    [InlineData("drag-to-tab", "light")]
    [InlineData("missing", "dark")]
    [InlineData("missing", "light")]
    [InlineData("import", "dark")]
    [InlineData("menu", "dark")]
    [InlineData("many-boards", "dark")]
    [InlineData("small-tiles", "dark")]
    [InlineData("large-tiles", "light")]
    [InlineData("focus", "dark")]
    [InlineData("board", PseudoLanguage.Theme)]
    [InlineData("search", PseudoLanguage.Theme)]
    [InlineData("nothing-found", PseudoLanguage.Theme)]
    [InlineData("empty-library", PseudoLanguage.Theme)]
    [InlineData("empty-board", PseudoLanguage.Theme)]
    [InlineData("drag", PseudoLanguage.Theme)]
    [InlineData("drag-to-tab", PseudoLanguage.Theme)]
    [InlineData("missing", PseudoLanguage.Theme)]
    [InlineData("import", PseudoLanguage.Theme)]
    [InlineData("menu", PseudoLanguage.Theme)]
    [InlineData("menu-narrow", PseudoLanguage.Theme)]
    [InlineData("many-boards", PseudoLanguage.Theme)]
    [InlineData("small-tiles", PseudoLanguage.Theme)]
    [InlineData("large-tiles", PseudoLanguage.Theme)]
    [InlineData("focus", PseudoLanguage.Theme)]
    [InlineData("menu-move", PseudoLanguage.Theme)]
    [InlineData("menu-move-narrow", PseudoLanguage.Theme)]
    [InlineData("menu-missing", PseudoLanguage.Theme)]
    public async Task TheSoundboardCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp();
        await app.StartAsync();
        if (state != "empty-library")
        {
            var ids = await app.AddSoundsAsync([.. Sounds.Select(sound => sound.Name)]);
            app.Services.Session.TryEdit(library =>
            {
                foreach (var (id, sound) in ids.Zip(Sounds))
                {
                    library.SetSoundLook(id, sound.Color, sound.Emoji, null);
                }

                foreach (var (index, chord) in (IEnumerable<(int, string)>)[(0, "F6"), (1, "Ctrl+F6"), (2, "Numpad3"), (5, "Ctrl+Shift+Alt+PageDown"), (7, "Mouse4"), (12, "K")])
                {
                    library.SetSoundHotkey(ids[index], HotkeySetting.For(Chord.Parse(chord)));
                }

                library.SetSoundFavorite(ids[1], true);
                library.SetSoundFavorite(ids[7], true);
                library.SetBoardSounds(library.AddBoard("Reactions").Id, ids);
                library.AddBoard("Music");
                library.AddBoard("Effects");
            });
        }

        using var driver = new SoundboardDriver(
            app,
            PlayerBarTests.Themes.Named(theme),
            state.EndsWith("narrow", StringComparison.Ordinal) ? 640 : 1280,
            state.EndsWith("narrow", StringComparison.Ordinal) ? 600 : 800);
        if (state != "empty-library")
        {
            driver.Page.SelectedTab = driver.Page.Tabs[2];
            SoundboardDriver.Settle();
            app.Services.Playback.Play(driver.Id("Drum roll"));
            var voices = new VoiceInfo[1];
            app.Engine.GetVoices(voices);
            app.Engine.Move(voices[0].Voice, voices[0].Duration * 0.4);
            app.Services.Playback.Play(driver.Id("Applause"));
            app.Engine.GetVoices(voices = new VoiceInfo[2]);
            app.Services.Playback.Pause(voices[1].Voice);
        }

        Prepare(driver, state);
        driver.Poll();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        using var picture = TestApp.Capture(driver.Window);

        Assert.NotEqual(0, picture.PixelSize.Width);
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"soundboard-{state}-{theme}.png"), new PngBitmapEncoderOptions());
        }
    }

    private static void Prepare(SoundboardDriver driver, string state)
    {
        switch (state)
        {
            case "search":
                driver.Page.SearchText = "a r";
                break;
            case "nothing-found":
                driver.Page.SearchText = "kazoo";
                break;
            case "empty-board":
                driver.Page.SelectedTab = driver.Page.Tabs[3];
                break;
            case "drag":
                driver.Drag(driver.Tile("Air horn"), driver.PointOn(driver.Tile("Quack"), 0.95, 0.7));
                break;
            case "drag-to-tab":
                driver.Drag(driver.Tile("Air horn"), driver.PointOn(driver.Tab("Effects")));
                break;
            case "missing":
                driver.LoseFiles();
                break;
            case "import":
                _ = driver.Page.DropAsync(driver.CreateFiles([.. Enumerable.Range(1, 3000).Select(i => $"Sound {i}")]));
                break;
            case "menu" or "menu-narrow":
                driver.Click(driver.Tile("Air horn"), Avalonia.Input.MouseButton.Right);
                driver.MenuItemNamed(Texts.Menu_AddToBoard).IsSubMenuOpen = true;
                break;
            case "menu-move" or "menu-move-narrow":
                driver.Click(driver.Tile("Air horn"), Avalonia.Input.MouseButton.Right);
                driver.MenuItemNamed(Texts.Menu_Move).IsSubMenuOpen = true;
                break;
            case "menu-missing":
                driver.LoseFiles();
                driver.Click(driver.Tile("Air horn"), Avalonia.Input.MouseButton.Right);
                break;
            case "many-boards":
                driver.App.Services.Session.TryEdit(library =>
                {
                    for (var i = 1; i <= 9; i++)
                    {
                        library.AddBoard($"A board with a long name {i}");
                    }
                });
                break;
            case "small-tiles":
                driver.Page.TileSize = 120;
                break;
            case "large-tiles":
                driver.Page.TileSize = 260;
                break;
            case "focus":
                driver.Grid.FocusTile(6);
                break;
        }

        SoundboardDriver.Settle();
    }
}
