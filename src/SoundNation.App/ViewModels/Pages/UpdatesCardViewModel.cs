using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.Updates;
using SoundNation.Core.Localization;
using SoundNation.Core.Updates;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One line in a list to choose from.
/// </summary>
internal sealed record UpdateChoice<T>(string Name, T Value)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// The card "Updates" on the Settings page.
/// </summary>
internal sealed partial class UpdatesCardViewModel : ViewModelBase
{
    private static readonly Uri Releases = new(UpdateFeed.RepositoryUrl + "/releases");

    private readonly AppServices _services;

    public UpdatesCardViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets a value indicating whether this copy updates itself.</summary>
    public bool CanUpdate => _services.Updates is not null;

    /// <summary>Gets what can be done about updates.</summary>
    public IReadOnlyList<UpdateChoice<UpdateMode>> Modes { get; } =
    [
        new(Texts.Updates_ModeOff, UpdateMode.Off),
        new(Texts.Updates_ModeNotify, UpdateMode.Notify),
        new(Texts.Updates_ModeAutomatic, UpdateMode.Automatic),
    ];

    /// <summary>Gets or sets what is done, or <see langword="null"/> while the user has not said so.</summary>
    public UpdateChoice<UpdateMode>? Mode
    {
        get => Modes.FirstOrDefault(choice => choice.Value == _services.Settings.Current.Updates.Mode);
        set
        {
            if (value is not null)
            {
                Save(updates => updates with { Mode = value.Value });
            }
        }
    }

    /// <summary>Gets the kinds of releases.</summary>
    public IReadOnlyList<UpdateChoice<UpdateChannel>> Channels { get; } = [new(Texts.Updates_Stable, UpdateChannel.Stable), new(Texts.Updates_Beta, UpdateChannel.Beta)];

    /// <summary>Gets or sets which releases to look for.</summary>
    public UpdateChoice<UpdateChannel>? Channel
    {
        get => Channels.First(choice => choice.Value == CurrentChannel);
        set
        {
            // The list writes back what it was told to show, and that is not a choice.
            if (value is not null && value.Value != CurrentChannel)
            {
                Save(updates => updates with { Channel = value.Value });
            }
        }
    }

    /// <summary>Gets how the last check went.</summary>
    [ObservableProperty]
    public partial string CheckText { get; private set; } = "";

    /// <summary>Gets when the last check was, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? LastCheckText { get; private set; }

    /// <summary>Gets a value indicating whether a check is running.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial bool IsChecking { get; private set; }

    /// <summary>Gets what there is to download or to install, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? UpdateLine { get; private set; }

    /// <summary>Gets the words on the button that downloads, or <see langword="null"/> for no button.</summary>
    [ObservableProperty]
    public partial string? DownloadText { get; private set; }

    /// <summary>Gets a value indicating whether a download is running.</summary>
    [ObservableProperty]
    public partial bool IsDownloading { get; private set; }

    /// <summary>Gets how much of the download is done, in percent.</summary>
    [ObservableProperty]
    public partial int DownloadPercent { get; private set; }

    private UpdateChannel CurrentChannel => _services.Settings.Current.Updates.EffectiveChannel(_services.Info.Version);

    /// <summary>Starts following what happens. Called when the page is shown.</summary>
    public void Attach()
    {
        _services.Settings.Changed += OnChanged;
        _services.Updates?.StateChanged += OnChanged;
        Update();
    }

    /// <summary>Stops following. Called when the page is left.</summary>
    public void Detach()
    {
        _services.Settings.Changed -= OnChanged;
        _services.Updates?.StateChanged -= OnChanged;
    }

    // The updater reports from the background.
    private void OnChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Update);

    private void Save(Func<UpdateSettings, UpdateSettings> change) =>
        _services.Settings.Save(settings => settings with { Updates = change(settings.Updates) });

    private bool CanCheckNow() => !IsChecking;

    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private void CheckNow() => _services.Updates?.CheckNow();

    [RelayCommand]
    private void Download() => _services.Updates?.Download();

    [RelayCommand]
    private async Task OpenReleasesAsync()
    {
        if (!await _services.Dialogs.OpenAsync(Releases))
        {
            _services.Notices.Show(Texts.Updates_PageFailed.With(Releases));
        }
    }

    private void Update()
    {
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(Channel));
        if (_services.Updates is not { } updates)
        {
            return;
        }

        var state = updates.State;
        IsChecking = state.Check == UpdateProgress.Running;
        CheckText = state switch
        {
            { Check: UpdateProgress.Running } => Texts.Updates_Checking,
            { Check: UpdateProgress.Failed } => Texts.Updates_CheckFailed,
            { Check: UpdateProgress.Done, Available: null, Ready: null } => Texts.Updates_UpToDate,
            { LastCheckUtc: null } => Texts.Updates_NeverChecked,
            _ => "",
        };
        LastCheckText = state.LastCheckUtc is { } time ? Texts.Updates_LastCheck.With(time.LocalDateTime) : null;
        UpdateLine = state switch
        {
            { Ready: { } ready } => UpdateText.Ready(ready),
            { Available: { } update, Download: UpdateProgress.Running } => Texts.Updates_Downloading.With(update.Version),
            { Available: { } update, Download: UpdateProgress.Failed } => UpdateText.DownloadFailed(update),
            { Available: { } update } => UpdateText.Available(update, updates.CurrentVersion),
            _ => null,
        };
        IsDownloading = state is { Available: not null, Download: UpdateProgress.Running };
        DownloadPercent = state.DownloadPercent;
        DownloadText = state.Available is null || IsDownloading ? null
            : state.Download == UpdateProgress.Failed ? Texts.Common_TryAgain
            : Texts.Updates_Download;
    }
}
