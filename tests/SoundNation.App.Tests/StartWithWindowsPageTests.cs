using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Startup;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core;
using SoundNation.Core.Paths;

namespace SoundNation.App.Tests;

/// <summary>
/// "Start with Windows" on the Settings page, with a registry in memory.
/// </summary>
public sealed class StartWithWindowsPageTests
{
    private const string Shown = "\"C:\\Programs\\SoundNation\\SoundNation.exe\"";
    private const string Hidden = Shown + " --minimized";

    [Theory]
    [InlineData(AppLayout.Installed, "SoundNation", @"C:\Programs\SoundNation\current\", @"C:\Programs\SoundNation\SoundNation.exe")]
    [InlineData(AppLayout.Installed, "SoundNation.UpdateTest", @"C:\Programs\Test\current", @"C:\Programs\Test\SoundNation.UpdateTest.exe")]
    [InlineData(AppLayout.Portable, "SoundNation", @"D:\Tools\SoundNation\", @"D:\Tools\SoundNation\SoundNation.exe")]
    [InlineData(AppLayout.Unpackaged, "SoundNation", @"D:\Build", @"D:\Build\SoundNation.exe")]
    public void AnInstalledCopyStartsThroughTheLauncherThatUpdatesKeep(AppLayout layout, string product, string folder, string program)
    {
        var registry = new FakeStartupRegistry();

        WindowsStartup.Create(new AppInfo(product, "0.1.0", sourceRevision: null), layout, folder, registry).TurnOn(hidden: true);

        Assert.Equal($"\"{program}\" --minimized", registry.Command);
        Assert.True(StartupArguments.Parse(["--minimized"]).StartMinimized);
    }

    [AvaloniaFact]
    public async Task TheSwitchWritesTheEntryAndStartsHiddenUnlessToldOtherwise()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);
        Assert.False(bench.Find<ToggleSwitch>("StartWithWindowsSwitch").IsChecked);
        Assert.False(bench.Find<ToggleSwitch>("StartHiddenSwitch").IsEffectivelyVisible);

        Toggle(bench, "StartWithWindowsSwitch", true);
        Assert.Equal(Hidden, bench.App.Registry.Command);
        Assert.True(bench.Find<ToggleSwitch>("StartHiddenSwitch").IsChecked);

        Toggle(bench, "StartHiddenSwitch", false);
        Assert.Equal(Shown, bench.App.Registry.Command);
        Assert.False(bench.App.Settings.Current.StartHidden);

        // The choice is remembered while the entry is gone.
        Toggle(bench, "StartWithWindowsSwitch", false);
        Assert.Null(bench.App.Registry.Command);
        Toggle(bench, "StartWithWindowsSwitch", true);
        Assert.Equal(Shown, bench.App.Registry.Command);
    }

    [AvaloniaFact]
    public async Task ThePageShowsWhatTheRegistrySaysAndLooksAgainWhenTheWindowIsUsedAgain()
    {
        using var bench = new SetupBench(SetupBench.Done with { StartHidden = true });
        bench.App.Registry.Command = Shown;
        await bench.ShowAsync(AppPage.Settings);
        Assert.True(bench.Find<ToggleSwitch>("StartWithWindowsSwitch").IsChecked);
        Assert.False(bench.Find<ToggleSwitch>("StartHiddenSwitch").IsChecked);

        // The user turns it off in Windows and comes back.
        bench.App.Registry.Approval = [3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        var other = new Window();
        other.Show();
        bench.Window.Activate();
        Dispatcher.UIThread.RunJobs();
        other.Close();

        Assert.Contains("turned off in Windows", bench.Find<TextBlock>("StartupNote").Text, StringComparison.Ordinal);
        bench.Press("WindowsStartupButton");
        Assert.Equal(new Uri("ms-settings:startupapps"), Assert.Single(bench.App.Dialogs.Opened));

        // Nothing was changed by looking.
        Assert.Equal(Shown, bench.App.Registry.Command);
        Assert.Empty(bench.App.Store.Saved);
    }

    [AvaloniaFact]
    public async Task AnEntryOfAnotherCopyIsNamedAndTakenOverOnlyByTurningItOn()
    {
        const string Other = "\"D:\\Portable\\SoundNation.exe\"";
        using var bench = new SetupBench(SetupBench.Done);
        bench.App.Registry.Command = Other;
        await bench.ShowAsync(AppPage.Settings);

        Assert.False(bench.Find<ToggleSwitch>("StartWithWindowsSwitch").IsChecked);
        Assert.Contains(Other, bench.Find<TextBlock>("StartupNote").Text, StringComparison.Ordinal);
        Assert.Equal(Other, bench.App.Registry.Command);

        Toggle(bench, "StartWithWindowsSwitch", true);
        Assert.Equal(Hidden, bench.App.Registry.Command);
        Assert.False(bench.Find<TextBlock>("StartupNote").IsVisible);
    }

    [AvaloniaFact]
    public async Task AnEntryThatAnotherCopyTookMeanwhileIsNotOverwritten()
    {
        const string Other = "\"D:\\Other\\SoundNation.exe\"";
        using var bench = new SetupBench(SetupBench.Done);
        bench.App.Registry.Command = Hidden;
        await bench.ShowAsync(AppPage.Settings);
        bench.App.Registry.Command = Other;

        Toggle(bench, "StartHiddenSwitch", false);

        Assert.Equal(Other, bench.App.Registry.Command);
        Assert.Contains("another copy", bench.Find<TextBlock>("StartupNote").Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AsAdministratorTheSwitchIsOffLimitsAndSaysWhy()
    {
        using var bench = new SetupBench(SetupBench.Done, isElevated: true);
        bench.App.Registry.Command = Hidden;
        await bench.ShowAsync(AppPage.Settings);

        Assert.False(bench.Find<ToggleSwitch>("StartWithWindowsSwitch").IsEffectivelyEnabled);
        Assert.False(bench.Find<ToggleSwitch>("StartHiddenSwitch").IsEffectivelyEnabled);
        Assert.Contains("administrator", bench.Find<TextBlock>("StartupNote").Text, StringComparison.Ordinal);

        ((SettingsPageViewModel)bench.Page).Startup.IsOn = false;
        Assert.Equal(Hidden, bench.App.Registry.Command);
    }

    [AvaloniaFact]
    public async Task ARegistryThatRefusesIsSaidAndTheSwitchStaysTrue()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);
        var startup = ((SettingsPageViewModel)bench.Page).Startup;

        bench.App.Registry.WriteFailure = new UnauthorizedAccessException("secret detail");
        startup.IsOn = true;
        Assert.False(startup.IsOn);
        Assert.Equal("Windows did not let SoundNation change this setting.", startup.Note);

        bench.App.Registry.WriteFailure = null;
        startup.IsOn = true;
        Assert.True(startup.IsOn);
        Assert.Null(startup.Note);

        bench.App.Registry.ReadFailure = new UnauthorizedAccessException("secret detail");
        startup.Refresh();
        Assert.False(startup.CanChange);
        Assert.Equal("Windows does not let SoundNation read this setting.", startup.Note);
        Assert.DoesNotContain(bench.App.LogLines, line => line.Contains("secret", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void APathThatWindowsWouldNotStartIsSaid()
    {
        using var app = new TestApp(programFolder: $@"C:\{new string('x', 250)}\current");
        var startup = new StartupSettingsViewModel(app.Services);

        startup.Refresh();
        startup.IsOn = true;

        Assert.False(startup.CanChange);
        Assert.Contains("too long", startup.Note, StringComparison.Ordinal);
        Assert.Null(app.Registry.Command);
    }

    private static void Toggle(SetupBench bench, string name, bool value)
    {
        var toggle = bench.Find<ToggleSwitch>(name);
        Assert.True(toggle.IsEffectivelyVisible && toggle.IsEffectivelyEnabled);
        toggle.IsChecked = value;
        Dispatcher.UIThread.RunJobs();
    }
}
