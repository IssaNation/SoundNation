using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Library;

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

        // A search, once and not for each letter.
        foreach (var text in new[] { "Z", "Ze", "Zeb", "Zebr", "Zebra" })
        {
            driver.Page.SearchText = text;
            SoundboardDriver.Settle();
        }

        await TestApp.WaitUntilAsync(() => said.Count > 0);
        Assert.Contains("Zebra", Assert.Single(Take(said)), StringComparison.Ordinal);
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
    public async Task AMissingDeviceIsSaidOnceAlthoughThePageAndTheStripShowIt()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        app.Services.NavigateTo(AppPage.Devices);
        SoundboardDriver.Settle();
        var said = Listen(driver);

        app.Engine.SetStatus(app.Services.Audio.GetStatus(EndpointRole.Me) with { State = EndpointState.Waiting, Problem = EndpointProblem.NotPresent });

        var all = Take(said);
        Assert.NotEmpty(all);
        Assert.Equal(all.Distinct(), all);
        Assert.True(driver.Window.GetVisualDescendants().OfType<TextBlock>().Count(block => block.IsEffectivelyVisible && block.Text == all[0]) > 1);
    }

    [AvaloniaFact]
    public async Task ANoticeThatComesAgainAfterTheWindowWasHiddenIsSaidAgain()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app);
        var said = Listen(driver);
        app.Services.Notices.Show("Airhorn is ready now.");
        Assert.Single(Take(said));

        driver.Window.Hide();
        app.Services.Notices.Dismiss();
        app.Services.Notices.Say("Nobody is there.");
        SoundboardDriver.Settle();
        driver.Window.Show();
        Assert.Empty(Take(said));

        // Not in the moment in which the same text would only be an echo.
        await Task.Delay(600, TestContext.Current.CancellationToken);
        app.Services.Notices.Show("Airhorn is ready now.");
        Assert.Equal(["Airhorn is ready now."], Take(said));
    }

    [AvaloniaFact]
    public async Task ASoundThatIsOnlyForTheUserSaysNothing()
    {
        using var app = new TestApp();
        using var driver = await SoundboardDriver.OpenAsync(app, "Airhorn");
        var others = app.Services.Audio.GetStatus(EndpointRole.Others);
        app.Engine.SetStatus(others with { State = EndpointState.Running, Problem = EndpointProblem.None });
        var id = driver.Id("Airhorn");
        driver.App.Services.Session.TryEdit(library => library.SetSoundPlay(id, SoundPlaySettings.Default with { Audience = SoundAudience.Me }));
        SoundboardDriver.Settle();
        var said = Listen(driver);

        driver.Click(driver.Tile("Airhorn"));
        driver.Poll();

        Assert.NotNull(driver.Page.PlayerBar.Note);
        Assert.Empty(Take(said));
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
