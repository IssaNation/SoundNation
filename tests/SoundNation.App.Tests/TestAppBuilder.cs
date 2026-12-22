using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(SoundNation.App.Tests.TestAppBuilder))]

namespace SoundNation.App.Tests;

/// <summary>
/// Runs the real <see cref="App"/> (its theme, styles and view locator) on Avalonia's headless
/// platform, so UI tests need no desktop. It draws as the app does, but into memory only.
/// </summary>
internal static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false });
}
