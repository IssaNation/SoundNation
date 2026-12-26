using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;

namespace SoundNation.App.Tests;

/// <summary>
/// The Microphone page in the window, used through one of its cards.
/// </summary>
/// <typeparam name="TCard">The card.</typeparam>
internal sealed class MicrophoneDriver<TCard> : IDisposable
    where TCard : UserControl
{
    public MicrophoneDriver(TestApp app, double width = 1280, ThemeVariant? theme = null)
    {
        Window = app.ShowWindow(theme);
        (Window.Width, Window.Height) = (width, width > 1000 ? 800 : 480);
        app.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
    }

    public MainWindow Window { get; }

    public MicrophonePageViewModel ViewModel => (MicrophonePageViewModel)((MainWindowViewModel)Window.DataContext!).CurrentPage;

    private TCard View => Window.GetVisualDescendants().OfType<TCard>().Single();

    public T Find<T>(string name)
        where T : Control => View.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    public ValueSlider Slider(string name) => Find<ContentControl>(name).GetVisualDescendants().OfType<ValueSlider>().Single();

    /// <summary>Gets the names of all that can be used in the card now.</summary>
    public IEnumerable<string?> Shown() => [.. View.GetVisualDescendants().OfType<Control>()
        .Where(control => control is not HelpMark && control is Button or ComboBox or RangeBase or Expander && control.IsEffectivelyVisible && control.TemplatedParent is null)
        .Select(control => control.Name)];

    /// <summary>Opens a part that is closed at first.</summary>
    public void Open(string expander)
    {
        Find<Expander>(expander).IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
    }

    public void Switch(string name)
    {
        var toggle = Find<ToggleSwitch>(name);
        Assert.True(toggle.IsEffectivelyVisible && toggle.IsEffectivelyEnabled);
        toggle.IsChecked = !toggle.IsChecked;
        Dispatcher.UIThread.RunJobs();
    }

    public void Press(string name)
    {
        var button = Find<Button>(name);
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    public void Key(Key key)
    {
        Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Draws the window after checking all of it, and keeps the pictures if someone wants to look at them.
    /// </summary>
    public void Draw(string name)
    {
        Dispatcher.UIThread.RunJobs();
        PlayerBarTests.Themes.Keep(TestApp.Capture(Window), $"{name}-1");
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is not { Length: > 0 })
        {
            return;
        }

        // For who looks at them, the rest too: the page is longer than the window. All of it has been checked.
        var scroll = Window.GetVisualDescendants().OfType<MicrophonePage>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
        for (var part = 2; part < 10; part++)
        {
            var before = scroll.Offset;
            scroll.Offset = before.WithY(before.Y + (scroll.Viewport.Height * 0.9));
            Dispatcher.UIThread.RunJobs();
            if (scroll.Offset == before)
            {
                break;
            }

            PlayerBarTests.Themes.Keep(TestApp.Draw(Window), $"{name}-{part}");
        }
    }

    public void Dispose() => Window.Close();
}
