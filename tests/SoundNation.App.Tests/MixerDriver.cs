using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// The mixer in the window, used with the mouse and the keyboard as a user would.
/// </summary>
internal sealed class MixerDriver : IDisposable
{
    private readonly bool _isOwner;

    /// <summary>Opens the window on the mixer.</summary>
    public MixerDriver(TestApp app, double width = 1280, double height = 800)
        : this(app, app.ShowWindow())
    {
        _isOwner = true;
        app.Services.NavigateTo(AppPage.Mixer);
        (Window.Width, Window.Height) = (width, height);
        SoundboardDriver.Settle();
        Rest();
    }

    /// <summary>Uses a window that shows the mixer already.</summary>
    public MixerDriver(TestApp app, MainWindow window) => (App, Window) = (app, window);

    public TestApp App { get; }

    public MainWindow Window { get; }

    public MixerPage View => Window.GetVisualDescendants().OfType<MixerPage>().Single();

    public MixerPageViewModel Page => (MixerPageViewModel)((MainWindowViewModel)Window.DataContext!).CurrentPage;

    public Control? Focused => Window.FocusManager?.GetFocusedElement() as Control;

    public static FAContentDialog? Dialog(Window window) => window.GetVisualDescendants().OfType<FAContentDialog>().FirstOrDefault();

    // Also in a flyout, which is a layer of the window here.
    public T Find<T>(string name)
        where T : Control =>
        Window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    /// <summary>Gets a part of a strip.</summary>
    public T In<T>(string strip, string name)
        where T : Control =>
        Strip(strip).GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    public Control Strip(string name) =>
        View.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "Hue" && border.DataContext is MixerStripViewModel strip && strip.Name == name);

    /// <summary>Gets the button of an app.</summary>
    public Button AppButton(string name) =>
        View.GetVisualDescendants().OfType<Button>().Single(button => button.DataContext is MixerAppViewModel && AutomationProperties.GetName(button) == name);

    /// <summary>Gets the names of the apps in a strip.</summary>
    public string[] AppsIn(string strip) => [.. Strip(strip).GetVisualDescendants().OfType<Button>().Where(button => button.DataContext is MixerAppViewModel).Select(button => AutomationProperties.GetName(button)!)];

    public Point PointOn(Control control) => control.TranslatePoint(new(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;

    public void Click(Control control)
    {
        Rest();
        var point = PointOn(control);
        Window.MouseMove(point);
        Window.MouseDown(point, MouseButton.Left);
        Window.MouseUp(point, MouseButton.Left);
        SoundboardDriver.Settle();
    }

    /// <summary>Opens the flyout of an app.</summary>
    public void Open(string app)
    {
        var button = AppButton(app);
        button.BringIntoView();
        SoundboardDriver.Settle();
        Click(button);
    }

    public void Press(Key key)
    {
        Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }

    /// <summary>Drags an app over a channel, and does not let go.</summary>
    /// <returns>Where the pointer is.</returns>
    public Point Drag(string app, MixerChannel channel)
    {
        var button = AppButton(app);
        button.BringIntoView();
        Rest();
        var start = PointOn(button);
        var target = PointOn(Strip(Page.Channels[(int)channel].Name));
        Window.MouseMove(start);
        Window.MouseDown(start, MouseButton.Left);
        Window.MouseMove(start + new Point(8, 0), RawInputModifiers.LeftMouseButton);
        Window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        SoundboardDriver.Settle();
        return target;
    }

    public void Drop(Point point)
    {
        Window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Window.MouseUp(point, MouseButton.Left);
        SoundboardDriver.Settle();
    }

    public void Dispose()
    {
        if (_isOwner)
        {
            Window.Close();
        }
    }

    // The page and the navigation glide into place, and the mouse would miss what is still on its way.
    private void Rest()
    {
        for (var (place, rest) = (default(Point?), 0); rest < 5;)
        {
            Thread.Sleep(10);
            SoundboardDriver.Settle();
            var now = View.TranslatePoint(new(View.Bounds.Width, View.Bounds.Height), Window);
            rest = now == place ? rest + 1 : 0;
            place = now;
        }
    }
}
