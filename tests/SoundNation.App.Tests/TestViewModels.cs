using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.App.Startup;
using SoundNation.App.ViewModels;
using SoundNation.Core;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// View models wired to fakes, for tests that need a window but nothing that happens in it.
/// </summary>
internal static class TestViewModels
{
    public static readonly AppInfo Info = new("SoundNation", "0.0.1", sourceRevision: null);

    public static SettingsService Settings(AppSettings? initial = null, InMemorySettingsStore? store = null)
    {
        var loaded = initial ?? new AppSettings();
        return new SettingsService(store ?? new InMemorySettingsStore(loaded), loaded);
    }

    /// <summary>
    /// Makes the main window's view model with nothing started. Its folders are never made.
    /// </summary>
    public static MainWindowViewModel MainWindow()
    {
        var paths = TestApp.PathsIn(Path.Combine(Path.GetTempPath(), "SoundNation.Tests", Guid.NewGuid().ToString("N")));
        return new(new(Info, paths, Settings(TestApp.SetUp), new FakeAudioEngine(), new FakeAudioDeviceCatalog(), new FakeDialogs(), new FakeGlobalHotkeys(), MediaDecoders.InThisProcess(), new FakePrograms(), new AppLog(paths.LogsDirectory, TimeProvider.System))
        {
            StartWithWindows = WindowsStartup.Create(Info, paths.Layout, paths.LibraryDirectory, new FakeStartupRegistry()),
        });
    }
}
