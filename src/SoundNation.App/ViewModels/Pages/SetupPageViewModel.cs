using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// What a new user sees first. No device is in use before they have chosen one.
/// </summary>
internal sealed partial class SetupPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public SetupPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    [RelayCommand]
    private void ChooseDevices() => Complete(AppPage.Devices);

    [RelayCommand]
    private void Skip() => Complete(AppPage.Soundboard);

    private void Complete(AppPage next)
    {
        _services.Settings.Save(settings => settings with { Setup = settings.Setup with { Completed = true } });
        _services.NavigateTo(next);
    }
}
