using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(SoundNation.App.Tests.TestAppBuilder))]

// Avalonia keeps lists of its controls' properties and events that only one thread may write. A test beside the UI thread that is the first to
// use a control would write them while a test on the UI thread does, and then all others fail. Most run on that one thread anyway.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SoundNation.App.Tests;

/// <summary>
/// Runs the real <see cref="App"/> (its theme, styles and view locator) on Avalonia's headless
/// platform, so UI tests need no desktop. It draws as the app does, but into memory only.
/// </summary>
internal static class TestAppBuilder
{
    // Avalonia raises Loaded through one queue for the whole process. A control that comes while a test is being taken
    // down leaves the queue waiting for a dispatcher that is gone, and no later test would see Loaded again: dialogs
    // would stay without buttons. Avalonia's own tests call this too, but its headless session does not.
    private static readonly Action ResetLoadedQueue =
        typeof(Control).GetMethod("ResetLoadedQueueForUnitTests", BindingFlags.NonPublic | BindingFlags.Static)?.CreateDelegate<Action>()
        ?? throw new InvalidOperationException("Avalonia has changed how it raises Loaded.");

    /// <summary>Runs before each test.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false }).AfterSetup(_ => ResetLoadedQueue());
}
