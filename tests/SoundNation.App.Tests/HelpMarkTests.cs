using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.Core.Localization;

namespace SoundNation.App.Tests;

/// <summary>
/// The question marks that explain what is beside them.
/// </summary>
public sealed class HelpMarkTests
{
    [AvaloniaFact]
    public void ItIsRightBehindTheTitleAndNamedAfterIt()
    {
        var panel = Create("Low-impact mode", "Uses less.");
        var window = Show(panel, 400);
        var (title, mark) = Parts(panel);

        Assert.True(mark.IsVisible);
        Assert.InRange(mark.Bounds.X - title.Bounds.Right, 0, 8);
        Assert.InRange(mark.Bounds.Center.Y - title.Bounds.Center.Y, -2, 2);
        Assert.Equal(title.Bounds.Height, panel.DesiredSize.Height);
        var peer = ControlAutomationPeer.CreatePeerForElement(mark);
        Assert.Equal(("About Low-impact mode", "Uses less."), (peer.GetName(), peer.GetHelpText()));

        // A title can change.
        title.Text = "Another";
        Assert.Equal("About Another", peer.GetName());
        window.Close();
    }

    [AvaloniaFact]
    public void ALongTitleLeavesRoomForItInItsFirstLine()
    {
        var panel = Create("Keep running in the notification area when the window is closed", "Your hotkeys go on.");
        var window = Show(panel, 200);
        var (title, mark) = Parts(panel);

        Assert.True(title.TextLayout.TextLines.Count > 1);
        Assert.True(mark.Bounds.Right <= 200);
        Assert.InRange(mark.Bounds.Center.Y, 0, title.TextLayout.TextLines[0].Height);
        window.Close();
    }

    [AvaloniaFact]
    public void WithoutAnExplanationThereIsNone()
    {
        var panel = Create("Nothing to say", null);
        var window = Show(panel, 400);
        var (title, mark) = Parts(panel);
        Assert.False(mark.IsVisible);
        Assert.Equal(title.DesiredSize.Width, panel.DesiredSize.Width);

        (panel.Help, panel.MoreHelp) = ("One.", "Two.");
        Assert.True(mark.IsVisible);
        Assert.Equal(["One.", "Two."], mark.Help!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        window.Close();
    }

    [AvaloniaFact]
    public void OneWithoutATitleIsNamedByWhatItExplains()
    {
        var mark = new HelpMark { Help = "Higher or lower.", Subject = "Pitch" };

        Assert.Equal("About Pitch", ControlAutomationPeer.CreatePeerForElement(mark).GetName());
    }

    [AvaloniaFact]
    public async Task TheKeyboardOpensAndClosesIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Settings);
        SoundboardDriver.Settle();
        var mark = window.GetVisualDescendants().OfType<HelpMark>().First(mark => mark.Help == Texts.Settings_CloseToTrayHint);
        Assert.False(IsShown());

        mark.Focus(NavigationMethod.Tab);
        Press(Key.Enter);
        Assert.True(IsShown());
        Press(Key.Escape);
        Assert.False(IsShown());
        Assert.Same(mark, window.FocusManager!.GetFocusedElement());
        window.Close();

        bool IsShown() => window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && text.Text == Texts.Settings_CloseToTrayHint);

        void Press(Key key)
        {
            window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            SoundboardDriver.Settle();
        }
    }

    private static WithHelp Create(string title, string? help)
    {
        var panel = new WithHelp { Help = help, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        panel.Children.Add(new TextBlock { Text = title, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        return panel;
    }

    private static Window Show(WithHelp panel, double width)
    {
        var window = new Window { Width = width, Height = 200, Content = panel };
        window.Show();
        return window;
    }

    private static (TextBlock Title, HelpMark Mark) Parts(WithHelp panel) => (panel.Children.OfType<TextBlock>().Single(), panel.Children.OfType<HelpMark>().Single());
}
