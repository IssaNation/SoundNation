using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(SoundNation.App.Tests.TestAppBuilder))]

namespace SoundNation.App.Tests;

/// <summary>
/// Runs the real <see cref="App"/> (its theme, styles and view locator) on Avalonia's headless
/// platform, so UI tests need no desktop.
/// </summary>
internal static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
