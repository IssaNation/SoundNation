using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Soundboard;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

/// <summary>
/// The soundboard in the window, used with the mouse and the keyboard as a user would.
/// </summary>
internal sealed class SoundboardDriver : IDisposable
{
    public SoundboardDriver(TestApp app, ThemeVariant? theme = null, double width = 1280, double height = 800)
    {
        App = app;
        Window = app.ShowWindow(theme);
        (Window.Width, Window.Height) = (width, height);
        Settle();
        View = Window.GetVisualDescendants().OfType<SoundboardPage>().Single();

        // The page glides into place, and the mouse would miss what is still on its way.
        for (var (place, rest) = (default(Point?), 0); rest < 5;)
        {
            Thread.Sleep(10);
            Settle();
            var now = View.TranslatePoint(default, Window);
            rest = now == place ? rest + 1 : 0;
            place = now;
        }
    }

    public TestApp App { get; }

    public MainWindow Window { get; }

    public SoundboardPage View { get; }

    public SoundboardPageViewModel Page => (SoundboardPageViewModel)((MainWindowViewModel)Window.DataContext!).CurrentPage;

    public SoundLibrary Library => App.Services.Session.Library!;

    public LibrarySnapshot Snapshot => App.Services.Session.Snapshot;

    public TileGrid Grid => Find<TileGrid>("Tiles");

    /// <summary>Gets the names of the tiles that show, in their order.</summary>
    public string[] Names => [.. Page.Tiles.Select(tile => tile.Sound.Name)];

    /// <summary>Gets the names on the tabs.</summary>
    public string[] TabNames => [.. Page.Tabs.Select(tab => tab.Name)];

    /// <summary>Gets the name of the sound with the keyboard focus, or of another control that has it.</summary>
    public string? Focused => Window.FocusManager.GetFocusedElement() is Control control
        ? AutomationProperties.GetName(control) ?? control.Name
        : null;

    /// <summary>Opens the library and shows the page with these sounds.</summary>
    public static async Task<SoundboardDriver> OpenAsync(TestApp app, params string[] names)
    {
        await app.StartAsync();
        if (names.Length > 0)
        {
            await app.AddSoundsAsync(names);
        }

        return new(app);
    }

    public T Find<T>(string name)
        where T : Control =>
        View.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    public SoundTile Tile(string name) =>
        Grid.Children.OfType<SoundTile>().Single(tile => Grid.GetElementIndex(tile) >= 0 && AutomationProperties.GetName(tile) == name);

    public TileViewModel Model(string name) => Page.Tiles.Single(tile => tile.Sound.Name == name);

    public SoundId Id(string name) => Snapshot.Sounds.Single(sound => sound.Name == name).Id;

    public TabStripItem Tab(string name) =>
        View.GetVisualDescendants().OfType<TabStripItem>().Single(tab => AutomationProperties.GetName(tab) == name);

    /// <summary>Adds a board with these sounds, and opens its tab.</summary>
    public BoardId AddBoard(string name, params string[] sounds)
    {
        var board = default(BoardId);
        App.Services.Session.TryEdit(library =>
        {
            board = library.AddBoard(name).Id;
            library.SetBoardSounds(board, sounds.Select(Id));
        });
        Settle();
        Page.SelectedTab = Page.Tabs.Single(tab => tab.Board == board);
        Settle();
        return board;
    }

    public string[] SoundsOn(BoardId id)
    {
        Assert.True(Snapshot.TryGetBoard(id, out var board));
        return [.. board.Items.Select(item => Snapshot.Sounds.Single(sound => sound.Id == item.Sound).Name)];
    }

    /// <summary>Gets a point in the middle of a control, or at another place of it.</summary>
    public Point PointOn(Control control, double x = 0.5, double y = 0.5) =>
        control.TranslatePoint(new(control.Bounds.Width * x, control.Bounds.Height * y), Window)!.Value;

    public void Click(Control control, MouseButton button = MouseButton.Left)
    {
        var point = PointOn(control);
        Window.MouseMove(point);
        Window.MouseDown(point, button);
        Window.MouseUp(point, button);
        Settle();
    }

    public void Hover(Point point)
    {
        Window.MouseMove(point);
        Settle();
    }

    public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Settle();
    }

    /// <summary>Presses the mouse on a control and moves it, but does not let go.</summary>
    public void Drag(Control from, params Point[] way)
    {
        var start = PointOn(from);
        Window.MouseMove(start);
        Window.MouseDown(start, MouseButton.Left);
        foreach (var point in way)
        {
            Window.MouseMove(point, RawInputModifiers.LeftMouseButton);
            Settle();
        }
    }

    public void Drop(Point point)
    {
        Window.MouseUp(point, MouseButton.Left);
        Settle();
    }

    /// <summary>Clicks something in the menu that is open, or in a menu inside it.</summary>
    public void Choose(params string[] path)
    {
        foreach (var text in path[..^1])
        {
            MenuItemNamed(text).IsSubMenuOpen = true;
            Settle();
        }

        Click(MenuItemNamed(path[^1]));
    }

    public MenuItem MenuItemNamed(string text) =>
        Window.GetVisualDescendants().OfType<MenuItem>().Single(item => item.IsEffectivelyVisible && item.Header as string == text);

    public void Poll()
    {
        App.Services.Poll.Tick();
        Settle();
    }

    /// <summary>Makes sound files that the library does not have yet, in a folder of their own.</summary>
    public string[] CreateFiles(params string[] names)
    {
        var folder = Directory.CreateDirectory(Path.Combine(App.Directory, "new " + Guid.NewGuid().ToString("N"))).FullName;
        return
        [
            .. names.Select(name =>
            {
                var path = Path.Combine(folder, name + ".wav");
                File.WriteAllBytes(path, CreateWave());
                return path;
            }),
        ];
    }

    /// <summary>Takes away the files the library plays its sounds from.</summary>
    public void LoseFiles()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(App.Services.Paths.LibraryDirectory, "media")))
        {
            File.Delete(file);
        }

        foreach (var sound in Snapshot.Sounds)
        {
            Library.CheckMedia(sound.Id);
        }

        Settle();
    }

    public static string? StatusOf(SoundTile tile) => AutomationProperties.GetItemStatus(tile);

    public static AutomationPeer PeerOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    public static void Invoke(Control control)
    {
        PeerOf(control).GetProvider<IInvokeProvider>()!.Invoke();
        Settle();
    }

    /// <summary>Lets everything happen that waits, and lays the page out.</summary>
    public static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose() => Window.Close();

    // A tenth of a second of noise, different each time.
    private static byte[] CreateWave()
    {
        const int SampleRate = 48000;
        var samples = new byte[SampleRate / 10 * 2];
        for (var i = 0; i < samples.Length; i += 2)
        {
            BitConverter.TryWriteBytes(samples.AsSpan(i), (short)Random.Shared.Next(-2000, 2000));
        }

        return
        [
            .. "RIFF"u8, .. BitConverter.GetBytes(36 + samples.Length), .. "WAVEfmt "u8, .. BitConverter.GetBytes(16),
            .. BitConverter.GetBytes((short)1), .. BitConverter.GetBytes((short)1), .. BitConverter.GetBytes(SampleRate),
            .. BitConverter.GetBytes(SampleRate * 2), .. BitConverter.GetBytes((short)2), .. BitConverter.GetBytes((short)16),
            .. "data"u8, .. BitConverter.GetBytes(samples.Length), .. samples,
        ];
    }
}
