using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

/// <summary>
/// What a screen reader says without being asked. That everything has a name is checked by <see cref="ScreenCheck"/>.
/// </summary>
public sealed class ScreenReaderTests
{
    [AvaloniaFact]
    public async Task WhatComesByItselfAndMattersIsSaid()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var said = Listen(driver);

        // A message, which was hidden until now, and the next one in its place.
        app.Services.Notices.Show("Airhorn is ready now.");
        Assert.Equal(["Airhorn is ready now."], Take(said));
        app.Services.Notices.Show("Another message.");
        Assert.Equal(["Another message."], Take(said));
        app.Services.Notices.Dismiss();
        Assert.Empty(Take(said));

        // The result of an import, which everybody else sees.
        await driver.Page.DropAsync(driver.CreateFiles("Crickets", "Quack"));
        Assert.Equal(["2 sounds were added."], Take(said));

        driver.Page.SearchText = "Zebra";
        Assert.Contains(Take(said), text => text.Contains("Zebra", StringComparison.Ordinal));
        driver.Page.SearchText = "";
        Take(said);

        // The status strip.
        app.Engine.SetStatus(app.Services.Audio.GetStatus(EndpointRole.Me) with { State = EndpointState.Waiting, Problem = EndpointProblem.NotPresent });
        SoundboardDriver.Settle();
        var strip = ((MainWindowViewModel)driver.Window.DataContext!).StatusStrip.Text;
        Assert.NotNull(strip);
        Assert.Equal([strip], Take(said));
    }

    [AvaloniaFact]
    public async Task PlayingAndComingBackSayNothing()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        app.Services.Notices.Show("Airhorn is ready now.");
        SoundboardDriver.Settle();
        var said = Listen(driver);

        driver.Click(driver.Tile("Airhorn"));
        driver.Poll();
        Assert.Equal("Playing", SoundboardDriver.StatusOf(driver.Tile("Airhorn")));
        driver.Click(driver.Tile("Airhorn"));
        driver.Poll();

        // From the notification area.
        driver.Window.Hide();
        SoundboardDriver.Settle();
        driver.Window.Show();
        Assert.Empty(Take(said));

        foreach (var page in new[] { AppPage.Microphone, AppPage.Hotkeys, AppPage.Settings, AppPage.Soundboard })
        {
            app.Services.NavigateTo(page);
            SoundboardDriver.Settle();
        }

        Assert.Empty(Take(said));
    }

    [AvaloniaFact]
    public async Task ASwitchSaysItsStateOnlyOnce()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        app.Services.NavigateTo(AppPage.Settings);
        SoundboardDriver.Settle();

        var words = driver.Window.GetVisualDescendants().OfType<ToggleSwitch>().SelectMany(part => part.GetVisualDescendants().OfType<TextBlock>()).ToList();

        Assert.NotEmpty(words);
        Assert.DoesNotContain(words, word => ControlAutomationPeer.CreatePeerForElement(word).IsControlElement());
    }

    private static List<string> Listen(SoundboardDriver driver)
    {
        var said = new List<string>();
        driver.Window.AddHandler(LiveText.SaidEvent, (_, e) => said.Add(e.Text));
        return said;
    }

    private static string[] Take(List<string> said)
    {
        SoundboardDriver.Settle();
        string[] all = [.. said];
        said.Clear();
        return all;
    }
}
