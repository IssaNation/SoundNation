using SoundNation.App.Settings;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// View models wired to fakes: no audio hardware and no settings file.
/// </summary>
internal static class TestViewModels
{
    public static readonly AppInfo Info = new("SoundNation", "0.0.1", sourceRevision: null);

    public static SettingsService Settings(AppSettings? initial = null, InMemorySettingsStore? store = null)
    {
        var loaded = initial ?? new AppSettings();
        return new SettingsService(store ?? new InMemorySettingsStore(loaded), loaded);
    }

    public static MainWindowViewModel MainWindow(IAudioDeviceCatalog? catalog = null, SettingsService? settings = null) =>
        new(Info, catalog ?? new FakeAudioDeviceCatalog(), settings ?? Settings());
}
