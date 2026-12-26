using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Profiles;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Outputs;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The list to choose one of the engine's devices from, and its state in words. A choice is used and saved at once.
/// </summary>
internal sealed partial class DeviceChooserViewModel(AppServices services, EndpointRole role, string title, bool canRename = false) : ViewModelBase
{
    private bool _isRefreshing;

    /// <summary>Gets what the device is for.</summary>
    public string Title => title;

    /// <summary>Gets the devices to choose from.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DeviceChoice> Choices { get; private set; } = [];

    /// <summary>Gets or sets the chosen one. The list sets <see langword="null"/> while its lines change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRename), nameof(RenameName))]
    public partial DeviceChoice? Chosen { get; set; }

    /// <summary>Gets a value indicating whether to offer another name for the chosen device.</summary>
    public bool CanRename => canRename && Chosen is { Id: not null, FollowsOutput: false };

    /// <summary>Gets the words on that button for a screen reader.</summary>
    public string? RenameName => Texts.DeviceName_RenameNamed.With(services.DeviceNames.Of(Chosen?.Id, Chosen?.WindowsName));

    /// <summary>Gets the state of the device in words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction), nameof(IsWarning))]
    public partial EndpointAdvice? Status { get; private set; }

    /// <summary>
    /// Gets a value indicating whether to show the state: not while all is well and the list says which device it is. "Same as your output"
    /// does not say it if sounds cannot follow there, because others would hear them.
    /// </summary>
    public bool HasStatus => Status is not null
        && (services.Audio.GetStatus(role) is not { State: EndpointState.Running, Problem: EndpointProblem.None }
            || (Chosen?.FollowsOutput == true && !OutputSwitch.IsSame(services.Settings.Current.Audio.Me?.DeviceId, services.Outputs.CurrentId)));

    /// <summary>Gets a value indicating whether the state needs the user.</summary>
    public bool IsWarning => Status is { Severity: Severity.Warning };

    /// <summary>Gets a value indicating whether to offer the status's action. Choosing is what the list is for.</summary>
    public bool HasAction => Status is { Action: not (EndpointAction.None or EndpointAction.ChooseDevice) };

    /// <summary>
    /// Gets a value indicating whether the microphone is refused because it looks like the other end of the device others hear.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFeedback { get; private set; }

    /// <summary>Gets that the choice is only for the profile that is on, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? ProfileNote { get; private set; }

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
        ProfileNote = role == EndpointRole.Microphone ? ProfileTexts.DescribeOwn(services.Profiles, ProfilePart.Microphone) : null;
        OnPropertyChanged(nameof(HasStatus));
        _isRefreshing = false;
    }

    partial void OnChosenChanged(DeviceChoice? value)
    {
        // One that is not connected can only be the one that is chosen already.
        if (_isRefreshing || value is not { IsMissing: false })
        {
            return;
        }

        if (value.FollowsOutput)
        {
            services.Outputs.LetSoundsFollow();
        }
        else if (role == EndpointRole.Me)
        {
            services.Audio.SelectOwnHearing(value.Device);
        }
        else
        {
            services.Audio.SelectDevice(role, value.Device);
        }
    }

    [RelayCommand]
    private void Act() => services.Do(role, Status?.Action ?? EndpointAction.None);

    [RelayCommand]
    private Task RenameAsync() => Chosen is { Id: { } id, WindowsName: { } name } ? DeviceNameDialog.ShowAsync(services, id, name) : Task.CompletedTask;

    /// <summary>
    /// Allows the pair of devices all the same, after a question.
    /// </summary>
    [RelayCommand]
    private async Task UseAnywayAsync()
    {
        var before = services.Settings.Current.Audio;
        var isConfirmed = await services.Dialogs.ConfirmAsync(
            Texts.Device_UseAnywayTitle,
            Texts.Device_UseAnywayText.With(NameOf(before.Microphone), NameOf(before.Others)),
            Texts.Device_UseAnyway);

        // The question was about these two devices.
        var now = services.Settings.Current.Audio;
        if (isConfirmed && now.Microphone == before.Microphone && now.Others == before.Others)
        {
            services.Audio.AllowFeedbackPair();
        }

        string? NameOf(AudioDeviceChoice? device) => services.DeviceNames.Of(device?.DeviceId, device?.Name);
    }
}
