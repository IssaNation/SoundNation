using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The list to choose one of the engine's devices from, and its state in words. A choice is used and saved at once.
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
    [NotifyPropertyChangedFor(nameof(HasAction), nameof(IsWarning))]
    public partial EndpointAdvice? Status { get; private set; }

    /// <summary>Gets a value indicating whether the state needs the user.</summary>
    public bool IsWarning => Status is { Severity: Severity.Warning };

    /// <summary>Gets a value indicating whether to offer the status's action. Choosing is what the list is for.</summary>
    public bool HasAction => Status is { Action: not (EndpointAction.None or EndpointAction.ChooseDevice) };

    /// <summary>
    /// Gets a value indicating whether the microphone is refused because it looks like the other end of the device others hear.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFeedback { get; private set; }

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
        IsFeedback = services.Audio.GetStatus(role).Problem == EndpointProblem.FeedbackLoop;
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

    /// <summary>
    /// Allows the pair of devices all the same, after a question.
    /// </summary>
    [RelayCommand]
    private async Task UseAnywayAsync()
    {
        var before = services.Settings.Current.Audio;
        var isConfirmed = await services.Dialogs.ConfirmAsync(
            "Use this microphone anyway?",
            $"{before.Microphone?.Name} and {before.Others?.Name} belong to the same device. If one is the other end of the other, people hear your sounds " +
            "again and again, louder each time. Only go on if you know that this is a real microphone.",
            "Use it anyway");

        // The question was about these two devices.
        var now = services.Settings.Current.Audio;
        if (isConfirmed && now.Microphone == before.Microphone && now.Others == before.Others)
        {
            services.Audio.AllowFeedbackPair();
        }
    }
}
