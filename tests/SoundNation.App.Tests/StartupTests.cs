using Avalonia;
using Avalonia.Styling;
using SoundNation.App.Startup;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class StartupTests
{
    [Fact]
    public void NoArgumentsShowTheWindowAndFollowWindowsTheme()
    {
        var arguments = StartupArguments.Parse([]);

        Assert.False(arguments.StartMinimized);
        Assert.Null(arguments.Theme);
    }

    [Theory]
    [InlineData("--minimized")]
    [InlineData("--MINIMIZED")]
    public void MinimizedStartsInTheTray(string arg)
    {
        Assert.True(StartupArguments.Parse([arg]).StartMinimized);
    }

    [Fact]
    public void ThemeCanBeForcedForScreenshotsAndTests()
    {
        Assert.Equal(ThemeVariant.Dark, StartupArguments.Parse(["--theme=dark"]).Theme);
        Assert.Equal(ThemeVariant.Light, StartupArguments.Parse(["--theme=Light"]).Theme);
        Assert.Null(StartupArguments.Parse(["--theme=purple"]).Theme);
    }

    [Fact]
    public void UnknownArgumentsAreIgnored()
    {
        var arguments = StartupArguments.Parse(["--some-updater-switch", "value", "--minimized"]);

        Assert.True(arguments.StartMinimized);
        Assert.Null(arguments.Theme);
    }

    [Fact]
    public void TheGpuIsUsedByDefaultWithTheCpuAsFallback()
    {
        var options = RenderingOptions.ForSettings(new AppSettings());

        Assert.Equal([Win32RenderingMode.AngleEgl, Win32RenderingMode.Software], options.RenderingMode);
    }

    [Fact]
    public void LowImpactModeDrawsOnlyOnTheCpu()
    {
        var options = RenderingOptions.ForSettings(new AppSettings { LowImpactMode = true });

        Assert.Equal([Win32RenderingMode.Software], options.RenderingMode);
    }
}
