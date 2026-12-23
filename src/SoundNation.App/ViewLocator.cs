using Avalonia.Controls;
using Avalonia.Controls.Templates;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views.Pages;

namespace SoundNation.App;

/// <summary>
/// Maps each page view model to its view. An explicit map rather than the usual name-based
/// reflection lookup, so it survives trimming and Native AOT; add a line here for each new page.
/// </summary>
internal sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        MixerPageViewModel => new MixerPage(),
        SoundboardPageViewModel => new SoundboardPage(),
        MicrophonePageViewModel => new MicrophonePage(),
        DevicesPageViewModel => new DevicesPage(),
        ProfilesPageViewModel => new ProfilesPage(),
        HotkeysPageViewModel => new HotkeysPage(),
        SettingsPageViewModel => new SettingsPage(),
        SetupPageViewModel => new SetupPage(),
        _ => new TextBlock { Text = $"No view for {param?.GetType().Name}" },
    };

    public bool Match(object? data) => data is PageViewModel;
}
