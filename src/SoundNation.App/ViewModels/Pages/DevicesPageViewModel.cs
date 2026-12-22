using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// Which device the user hears sounds on, which one others hear, and the microphone.
/// </summary>
internal sealed class DevicesPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public DevicesPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Me = new(services, EndpointRole.Me, "You hear");
        Others = new(services, EndpointRole.Others, "Others hear");
        Microphone = new(services, EndpointRole.Microphone, "Your microphone");
    }

    /// <summary>Gets the device only the user hears.</summary>
    public DeviceChooserViewModel Me { get; }

    /// <summary>Gets the device others hear.</summary>
    public DeviceChooserViewModel Others { get; }

    /// <summary>Gets the microphone.</summary>
    public DeviceChooserViewModel Microphone { get; }

    public override void OnNavigatedTo()
    {
        _services.Devices.Changed += OnChanged;
        _services.Audio.StatusChanged += OnChanged;
        _services.Settings.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
        _ = _services.Devices.Load();
    }

    public override void OnNavigatedFrom()
    {
        _services.Devices.Changed -= OnChanged;
        _services.Audio.StatusChanged -= OnChanged;
        _services.Settings.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        Me.Refresh();
        Others.Refresh();
        Microphone.Refresh();
    }
}

/// <summary>
/// One of the choosers on the Devices page.
/// </summary>
internal sealed partial class DeviceChooserViewModel(AppServices services, EndpointRole role, string title) : ViewModelBase
{
    private bool _isRefreshing;

    /// <summary>Gets what the device is for.</summary>
    public string Title => title;

    /// <summary>Gets the devices to choose from.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DeviceChoice> Choices { get; private set; } = [];

    /// <summary>Gets or sets the chosen one. The list sets <see langword="null"/> while its lines change.</summary>
    [ObservableProperty]
    public partial DeviceChoice? Chosen { get; set; }

    /// <summary>Gets the state of the device in words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    public partial EndpointAdvice? Status { get; private set; }

    /// <summary>Gets a value indicating whether to offer the status's action. Choosing is what the list is for.</summary>
    public bool HasAction => Status is { Action: not (EndpointAction.None or EndpointAction.ChooseDevice) };

    /// <summary>
    /// Shows what is so now.
    /// </summary>
    public void Refresh()
    {
        _isRefreshing = true;
        var choices = services.Devices.GetChoices(role);
        if (!choices.SequenceEqual(Choices))
        {
            Choices = choices;
        }

        Chosen = services.Devices.GetChosen(role);
        Status = services.Audio.GetAdvice(role);
        _isRefreshing = false;
    }

    partial void OnChosenChanged(DeviceChoice? value)
    {
        // One that is not connected can only be the one that is chosen already.
        if (!_isRefreshing && value is { IsMissing: false })
        {
            services.Audio.SelectDevice(role, value.Device);
        }
    }

    [RelayCommand]
    private void Act() => services.Do(role, Status?.Action ?? EndpointAction.None);
}
