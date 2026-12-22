using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SoundNation.App.Hotkeys;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The box to choose a hotkey, in a window of its own between a text field and a button.
/// </summary>
public sealed class HotkeyBoxTests
{
    [AvaloniaFact]
    public async Task APressedKeyBecomesTheHotkeyAndThenHotkeysWorkAgain()
    {
        using var bench = await Bench.OpenAsync();
        Assert.Equal(("None", "Set"), (bench.Text, bench.SetButton.Content));

        bench.ClickSet();
        Assert.True(bench.App.Hotkeys.IsCapturing);
        Assert.StartsWith("Press a key", bench.Text, StringComparison.Ordinal);
        bench.Capture("Ctrl+F6");

        Assert.False(bench.App.Hotkeys.IsCapturing);
        Assert.Equal(("Ctrl + F6", "Change"), (bench.Text, bench.SetButton.Content));
        Assert.Equal("Ctrl+F6", bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll)!.Keys);
        Assert.Equal("Change hotkey for Stop all sounds", Bench.NameOf(bench.SetButton));

        bench.Click(bench.Find<Button>("ClearButton"));
        Assert.Equal("None", bench.Text);
        Assert.Null(bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll));
        Assert.True(bench.SetButton.IsFocused);
    }

    // The hotkey thread and the window hear of a key separately, and either can be first.
    [AvaloniaTheory]
    [InlineData(Key.Enter, "Enter", true)]
    [InlineData(Key.Enter, "Enter", false)]
    [InlineData(Key.Space, "Space", true)]
    [InlineData(Key.Space, "Space", false)]
    [InlineData(Key.Tab, "Tab", true)]
    [InlineData(Key.Tab, "Tab", false)]
    public async Task TheKeyThatWasChosenDoesNothingElse(Key key, string chord, bool isWindowFirst)
    {
        using var bench = await Bench.OpenAsync();
        bench.ClickSet();

        if (isWindowFirst)
        {
            bench.Down(key);
            bench.Capture(chord);
        }
        else
        {
            bench.Capture(chord);
            bench.Down(key);
        }

        // It is held for a while and repeats, long after the hotkey is known.
        await Task.Delay(400, TestContext.Current.CancellationToken);
        bench.Down(key);
        bench.Up(key);

        Assert.False(bench.App.Hotkeys.IsCapturing);
        Assert.True(bench.SetButton.IsFocused);
        Assert.Empty(bench.Heard);
        Assert.Equal(chord, bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll)!.Keys);

        // From then on it is a key like any other.
        bench.Press(Key.Tab);
        Assert.False(bench.SetButton.IsFocused);
    }

    [AvaloniaFact]
    public async Task AModifierByItselfIsKnownOnlyWhenItIsLetGoAndTakesNothingAfterwards()
    {
        using var bench = await Bench.OpenAsync();
        bench.ClickSet();

        bench.Down(Key.RightCtrl);
        bench.Up(Key.RightCtrl);
        bench.Capture("RightCtrl");
        Assert.Empty(bench.Heard);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        bench.Press(Key.A);
        Assert.Equal(["KeyDown A", "KeyUp A"], bench.Heard);
    }

    [AvaloniaFact]
    public async Task AfterACancelTheNextKeyIsTheWindows()
    {
        using var bench = await Bench.OpenAsync();
        bench.ClickSet();
        bench.Down(Key.Escape);
        Assert.False(bench.App.Hotkeys.IsCapturing);

        bench.Up(Key.Escape);
        Assert.Empty(bench.Heard);
        bench.Press(Key.A);
        Assert.Equal(["KeyDown A", "KeyUp A"], bench.Heard);
    }

    [AvaloniaFact]
    public async Task WhileItWaitsNoKeyAndNoExtraMouseButtonReachesTheWindow()
    {
        using var bench = await Bench.OpenAsync();
        bench.ClickSet();

        foreach (var key in (Key[])[Key.Tab, Key.Enter, Key.Space, Key.LeftAlt, Key.F10, Key.Down, Key.A, Key.Apps])
        {
            bench.Press(key);
        }

        foreach (var button in (MouseButton[])[MouseButton.XButton1, MouseButton.XButton2, MouseButton.Middle])
        {
            bench.Window.MouseDown(bench.Outside, button);
            bench.Window.MouseUp(bench.Outside, button);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Empty(bench.Heard);
        Assert.True(bench.App.Hotkeys.IsCapturing);
        Assert.True(bench.SetButton.IsFocused);

        // The button that is chosen is let go only later.
        bench.Capture("Mouse4");
        bench.Window.MouseDown(bench.Outside, MouseButton.XButton1);
        bench.Window.MouseUp(bench.Outside, MouseButton.XButton1);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(bench.Heard);
        Assert.Equal("Mouse 4 (back)", bench.Text);
    }

    [AvaloniaTheory]
    [InlineData("Escape")]
    [InlineData("Cancel")]
    [InlineData("ClickElsewhere")]
    [InlineData("RightClickElsewhere")]
    [InlineData("Focus")]
    [InlineData("Deactivated")]
    [InlineData("Minimized")]
    [InlineData("Hidden")]
    [InlineData("Closed")]
    [InlineData("Removed")]
    [InlineData("ParentHidden")]
    [InlineData("Disabled")]
    [InlineData("OtherHotkey")]
    [InlineData("OtherBox")]
    public async Task EverythingElseEndsIt(string how)
    {
        using var bench = await Bench.OpenAsync();
        bench.ClickSet();
        Assert.True(bench.App.Hotkeys.IsCapturing);
        var panel = (StackPanel)bench.Window.Content!;

        switch (how)
        {
            case "Escape":
                bench.Press(Key.Escape);
                Assert.Empty(bench.Heard);
                break;
            case "Cancel":
                bench.Click(bench.SetButton);
                break;
            case "ClickElsewhere":
                bench.Window.MouseDown(bench.Outside, MouseButton.Left);
                break;
            case "RightClickElsewhere":
                bench.Window.MouseDown(bench.Outside, MouseButton.Right);
                break;
            case "Focus":
                panel.Children[0].Focus();
                break;
            case "Deactivated":
                var other = new Window();
                other.Show();
                other.Activate();
                Dispatcher.UIThread.RunJobs();
                other.Close();
                break;
            case "Minimized":
                bench.Window.WindowState = WindowState.Minimized;
                break;
            case "Hidden":
                bench.Window.Hide();
                break;
            case "Closed":
                bench.Window.Close();
                break;
            case "Removed":
                panel.Children.Remove(bench.Box);
                break;
            case "ParentHidden":
                panel.IsVisible = false;
                break;
            case "Disabled":
                panel.IsEnabled = false;
                break;
            case "OtherHotkey":
                bench.Box.DataContext = new HotkeyBoxViewModel(bench.App.Services, HotkeyAction.Pause);
                break;
            case "OtherBox":
                var second = new HotkeyBox { DataContext = new HotkeyBoxViewModel(bench.App.Services, HotkeyAction.Pause) };
                panel.Children.Add(second);
                bench.Window.UpdateLayout();
                Invoke(second.FindControl<Button>("SetButton")!);
                Assert.True(((HotkeyBoxViewModel)second.DataContext!).IsCapturing);
                Assert.False(bench.Model.IsCapturing);

                // The one that waits now is not disturbed by the end of the first.
                Assert.True(bench.App.Hotkeys.IsCapturing);
                bench.Press(Key.Escape);
                break;
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.App.Hotkeys.IsCapturing);
        Assert.False(bench.Model.IsCapturing);
        Assert.Equal("None", bench.Text);

        // What is pressed now is not taken as the hotkey any more.
        bench.App.Hotkeys.Press("F6");
        Dispatcher.UIThread.RunJobs();
        Assert.Null(bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll));
    }

    [AvaloniaTheory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public async Task TheKeyThatStartsItIsLetGoBeforeItListens(Key key)
    {
        using var bench = await Bench.OpenAsync();
        bench.SetButton.Focus();

        bench.Down(key);
        bench.Down(key);
        Assert.False(bench.App.Hotkeys.IsCapturing);
        bench.Up(key);

        Assert.True(bench.App.Hotkeys.IsCapturing);
    }

    [AvaloniaFact]
    public async Task ADraftSaysWhoHasTheKeyAndTakesItOnlyWhenItIsSaved()
    {
        using var bench = await Bench.OpenAsync();
        var hotkeys = bench.App.Services.Hotkeys;
        var sound = (await bench.App.AddSoundsAsync("Airhorn"))[0];
        hotkeys.Set(HotkeyAction.StopAll, HotkeySetting.For(Chord.Parse("F6")));
        var draft = new HotkeyBoxViewModel(bench.App.Services, sound, isDraft: true);
        bench.Box.DataContext = draft;

        bench.ClickSet();
        bench.Capture("F6");

        Assert.Equal("Now used by Stop all sounds. It will be moved here.", bench.Line("NoteText"));
        Assert.Null(hotkeys.Get(sound));
        Assert.True(draft.IsChanged);

        Assert.True(draft.Save());
        Dispatcher.UIThread.RunJobs();
        draft.Refresh();
        Assert.Equal("F6", hotkeys.Get(sound)!.Keys);
        Assert.Null(hotkeys.Get(HotkeyAction.StopAll));
        Assert.Null(bench.Line("NoteText"));
    }

    [AvaloniaFact]
    public async Task AppliedAtOnceItSaysWhereTheHotkeyCameFrom()
    {
        using var bench = await Bench.OpenAsync();
        bench.App.Services.Hotkeys.Set(HotkeyAction.Pause, HotkeySetting.For(Chord.Parse("F6")));

        bench.ClickSet();
        bench.Capture("F6");

        Assert.Equal("Moved here from Turn hotkeys off or on.", bench.Line("NoteText"));
        Assert.Null(bench.App.Services.Hotkeys.Get(HotkeyAction.Pause));
    }

    [AvaloniaFact]
    public async Task OnlyKeysThatWindowsCanKeepCanBeKept()
    {
        using var bench = await Bench.OpenAsync();
        var box = bench.Find<CheckBox>("ReservedBox");
        Assert.False(box.IsEffectivelyVisible);

        bench.ClickSet();
        bench.Capture("F6");
        Assert.True(box.IsEffectivelyEnabled);
        box.IsChecked = true;
        Assert.True(bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll)!.Reserved);

        // Another key that can be kept goes on being kept.
        bench.ClickSet();
        bench.Capture("Pause");
        Assert.True(bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll)!.Reserved);

        bench.ClickSet();
        bench.Capture("Mouse4");
        Assert.False(box.IsEffectivelyEnabled);
        Assert.False(box.IsChecked);
        Assert.False(bench.App.Services.Hotkeys.Get(HotkeyAction.StopAll)!.Reserved);
        Assert.StartsWith("Only function keys", bench.Model.ReserveHint, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ItSaysWhatIsWrongWithTheHotkey()
    {
        using var bench = await Bench.OpenAsync();
        bench.App.Services.Hotkeys.Changed += (_, _) => bench.Model.Refresh();
        bench.App.Hotkeys.HeldElsewhere.Add(Chord.Parse("F6"));

        bench.ClickSet();
        bench.Capture("A");
        Assert.Equal(HotkeyText.Warn(Chord.Parse("A")), bench.Line("WarningText"));
        Assert.Null(bench.Line("NoteText"));

        bench.ClickSet();
        bench.Capture("F6");
        bench.Model.IsReserved = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(bench.Line("WarningText"));
        Assert.StartsWith("Another program", bench.Line("NoteText"), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task WithoutAKeyboardToListenToItSaysSo()
    {
        using var bench = await Bench.OpenAsync(new InvalidOperationException("No."));

        bench.ClickSet();

        Assert.Equal(bench.App.Services.Hotkeys.Failure, bench.Line("NoteText"));
        Assert.Equal("None", bench.Text);
        bench.Press(Key.A);
        Assert.Equal(["KeyDown A", "KeyUp A"], bench.Heard);
    }

    private static void Invoke(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Bench : IDisposable
    {
        private Bench(TestApp app)
        {
            App = app;
            Box = new() { DataContext = new HotkeyBoxViewModel(app.Services, HotkeyAction.StopAll) };
            Window = new()
            {
                Width = 500,
                Height = 400,
                Content = new StackPanel { Children = { new TextBox(), Box, new Button { Content = "Next", Height = 60 } } },
            };
            Window.Show();
            Dispatcher.UIThread.RunJobs();

            // What reaches the controls, as they hear it.
            Window.AddHandler(InputElement.KeyDownEvent, (_, e) => Heard.Add($"KeyDown {e.Key}"), RoutingStrategies.Bubble);
            Window.AddHandler(InputElement.KeyUpEvent, (_, e) => Heard.Add($"KeyUp {e.Key}"), RoutingStrategies.Bubble);
            Window.AddHandler(InputElement.PointerPressedEvent, (_, _) => Heard.Add("Pressed"), RoutingStrategies.Bubble);
            Window.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Heard.Add("Released"), RoutingStrategies.Bubble);
        }

        public TestApp App { get; }

        public Window Window { get; }

        public HotkeyBox Box { get; }

        public HotkeyBoxViewModel Model => (HotkeyBoxViewModel)Box.DataContext!;

        public List<string> Heard { get; } = [];

        public Button SetButton => Find<Button>("SetButton");

        public string? Text => Find<TextBlock>("ChordText").Text;

        public Point Outside { get; } = new(250, 390);

        public static async Task<Bench> OpenAsync(Exception? failure = null)
        {
            var app = new TestApp();
            app.Hotkeys.FailWith = failure;
            await app.StartAsync();
            return new(app);
        }

        public static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

        public T Find<T>(string name)
            where T : Control => Box.FindControl<T>(name)!;

        public string? Line(string name) => Find<TextBlock>(name) is { IsVisible: true } line ? line.Text : null;

        public void ClickSet()
        {
            Click(SetButton);
            Heard.Clear();
        }

        public void Click(Button button)
        {
            Window.UpdateLayout();
            var point = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The hotkey thread hears of it.</summary>
        public void Capture(string chord)
        {
            App.Hotkeys.Press(chord);
            Dispatcher.UIThread.RunJobs();
        }

        public void Press(Key key)
        {
            Down(key);
            Up(key);
        }

        public void Down(Key key)
        {
            Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        public void Up(Key key)
        {
            Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            Window.Close();
            App.Dispose();
        }
    }
}
