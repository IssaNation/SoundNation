using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// Which device the user hears sounds on, which one others hear, and the microphone.
/// </summary>
internal sealed partial class DevicesPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public DevicesPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Outputs = new(services);
        Me = new(services, EndpointRole.Me, Texts.Outputs_SoundsTitle, canRename: true);
        Others = new(services, EndpointRole.Others, Texts.Common_OthersHear, canRename: true);
        Microphone = new(services, EndpointRole.Microphone, Texts.Common_YourMicrophone, canRename: true);
        Check = new(services);
    }

    /// <summary>Gets the devices the user switches between.</summary>
    public OutputsCardViewModel Outputs { get; }

    /// <summary>Gets the device only the user hears.</summary>
    public DeviceChooserViewModel Me { get; }

    /// <summary>Gets the device others hear.</summary>
    public DeviceChooserViewModel Others { get; }

    /// <summary>Gets the microphone.</summary>
    public DeviceChooserViewModel Microphone { get; }

    /// <summary>Gets the test of the cable.</summary>
    public CableCheckViewModel Check { get; }

    /// <summary>Gets a value indicating whether to say where to get a virtual cable: there is none, and nothing else is chosen.</summary>
    [ObservableProperty]
    public partial bool IsCableMissing { get; private set; }

    /// <summary>Gets what became of the test sound.</summary>
    [ObservableProperty]
    public partial string? ChimeText { get; private set; }

    /// <summary>Gets the words for the button to the Microphone page.</summary>
    public string MicrophoneLinkText => _services.Audio.IsMicrophoneOn ? Texts.Devices_MicrophoneIsOn : Texts.Devices_MicrophoneIsOff;

    public override void OnNavigatedTo()
    {
        ChimeText = null;
        Outputs.Open();
        _services.Devices.Changed += OnChanged;
        _services.Audio.StatusChanged += OnChanged;
        _services.Settings.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
        _ = _services.Devices.Load();
    }

    public override void OnNavigatedFrom()
    {
        Outputs.Close();
        _services.Devices.Changed -= OnChanged;
        _services.Audio.StatusChanged -= OnChanged;
        _services.Settings.Changed -= OnChanged;
        Check.Cancel();
    }

    /// <summary>
    /// Ends the test of the cable. The view calls it when nobody can see the page any more.
    /// </summary>
    public void StopTest() => Check.Cancel();

    private void OnChanged(object? sender, EventArgs e)
    {
        Me.Refresh();
        Others.Refresh();
        Microphone.Refresh();
        Check.Refresh(Others.Chosen?.Device);
        IsCableMissing = _services.Devices.IsLoaded
            && Others.Chosen?.Id is null
            && KnownCables.FindPlaybackEnd(_services.Devices.Playback) is null;
        if (!CanPlayChime())
        {
            ChimeText = null;
        }

        PlayChimeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(MicrophoneLinkText));
    }

    private bool CanPlayChime() => _services.Audio.GetStatus(EndpointRole.Me).State == EndpointState.Running;

    [RelayCommand(CanExecute = nameof(CanPlayChime))]
    private void PlayChime() => ChimeText =
        !TestChime.IsLoudEnough(_services.Audio, AudioOutputs.Me) ? Texts.Common_ChimeTooQuiet
        : TestChime.Play(_services) ? Texts.Common_ChimePlays
        : Texts.Common_ChimeFailed;

    [RelayCommand]
    private Task OpenMakerPageAsync() => VirtualCable.OpenMakerPageAsync(_services);

    [RelayCommand]
    private void OpenMicrophonePage() => _services.NavigateTo(AppPage.Microphone);

    [RelayCommand]
    private void RunSetup() => _services.NavigateTo(AppPage.Setup);
}
