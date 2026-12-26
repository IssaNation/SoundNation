using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Core.Localization;
using SoundNation.Core.Outputs;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The list to choose where Windows plays, on the Mixer and the Devices page, and the way back.
/// </summary>
/// <remarks>It follows the services only between <see cref="Open"/> and <see cref="Close"/>.</remarks>
internal sealed partial class OutputPickerViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private bool _isRefreshing;

    public OutputPickerViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets the connected devices, those of the user's order first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    public partial IReadOnlyList<OutputChoice> Choices { get; private set; } = [];

    /// <summary>Gets or sets the device Windows plays to. Another choice switches to it. The list sets <see langword="null"/> while its lines change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRename), nameof(RenameName))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial OutputChoice? Chosen { get; set; }

    /// <summary>Gets a value indicating whether there is anything to choose.</summary>
    public bool CanChoose => Choices.Count > 0;

    /// <summary>Gets what the button for the way back says, or <see langword="null"/> if SoundNation has not switched.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    public partial string? BackText { get; private set; }

    public bool CanGoBack => BackText is not null;

    public bool CanRename => Chosen is not null;

    /// <summary>Gets the words on the button for another name, for a screen reader.</summary>
    public string? RenameName => Chosen is null ? null : Texts.DeviceName_RenameNamed.With(Chosen.Name);

    /// <summary>
    /// Begins to follow the services.
    /// </summary>
    public void Open()
    {
        _services.Outputs.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
    }

    /// <summary>
    /// Lets go of the services.
    /// </summary>
    public void Close() => _services.Outputs.Changed -= OnChanged;

    partial void OnChosenChanged(OutputChoice? value)
    {
        if (!_isRefreshing && value is not null)
        {
            _services.Outputs.SwitchTo(value.Id, OutputReason.Page);
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        _isRefreshing = true;
        var choices = _services.Outputs.GetChoices(hasAll: true);
        if (!choices.SequenceEqual(Choices))
        {
            Choices = choices;
        }

        Chosen = choices.FirstOrDefault(choice => OutputSwitch.IsSame(choice.Id, _services.Outputs.CurrentId));
        BackText = _services.Outputs.BeforeName is { } before ? Texts.Outputs_GoBack.With(before) : null;
        _isRefreshing = false;
    }

    [RelayCommand]
    private void GoBack() => _services.Outputs.GoBack(OutputReason.Page);

    [RelayCommand(CanExecute = nameof(CanRename))]
    private Task RenameAsync() =>
        Chosen is { } chosen && _services.Devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, chosen.Id)) is { } device
            ? DeviceNameDialog.ShowAsync(_services, device.Id, device.Name)
            : Task.CompletedTask;

    [RelayCommand]
    private void OpenSettings() => _services.NavigateTo(AppPage.Devices);
}
