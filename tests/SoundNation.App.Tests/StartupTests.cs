using Avalonia;
using SoundNation.App.Startup;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class StartupTests
{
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
