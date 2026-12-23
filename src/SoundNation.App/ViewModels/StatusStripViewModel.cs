using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Backups;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.App.Updates;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Backups;
using SoundNation.Core.Localization;
using SoundNation.Core.Updates;

namespace SoundNation.App.ViewModels;

/// <summary>
/// The line under the title bar that shows only when something needs the user: the most important thing,
/// with a button that helps, or two for a question.
/// </summary>
internal sealed partial class StatusStripViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly UiRefresh _refresh;

    // What the user has put away. It comes back only after it was gone.
    private readonly HashSet<string> _dismissed = [];
    private Line? _shown;

    public StatusStripViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        _refresh = new(Update);
        services.Audio.StatusChanged += OnChanged;
        services.Audio.Changed += OnChanged;
        services.Session.StateChanged += OnChanged;
        services.Settings.SaveEnded += OnSaveEnded;
        services.Hotkeys.Changed += OnChanged;
        services.Settings.Changed += OnChanged;
        services.Updates?.StateChanged += OnChanged;
        services.VoiceChanging.Changed += OnChanged;
        Update();
    }

    /// <summary>Gets the message, or <see langword="null"/> when there is no strip.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    public partial string? Text { get; private set; }

    /// <summary>Gets a value indicating whether something does not work, rather than is only good to know.</summary>
    [ObservableProperty]
    public partial bool IsWarning { get; private set; }

    /// <summary>Gets the words on the button, or <see langword="null"/> for no button.</summary>
    [ObservableProperty]
    public partial string? ActionText { get; private set; }

    /// <summary>Gets the words on the second button, or <see langword="null"/> for none.</summary>
    [ObservableProperty]
    public partial string? OtherActionText { get; private set; }

    /// <summary>Gets a value indicating whether there is a strip.</summary>
    public bool IsVisible => Text is not null;

    public void Dispose()
    {
        _services.Audio.StatusChanged -= OnChanged;
        _services.Audio.Changed -= OnChanged;
        _services.Session.StateChanged -= OnChanged;
        _services.Settings.SaveEnded -= OnSaveEnded;
        _services.Hotkeys.Changed -= OnChanged;
        _services.Settings.Changed -= OnChanged;
        _services.Updates?.StateChanged -= OnChanged;
        _services.VoiceChanging.Changed -= OnChanged;
        _refresh.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e) => _refresh.Request();

    private void OnSaveEnded(object? sender, Exception? error) => _refresh.Request();

    [RelayCommand]
    private void Act() => _shown?.Action?.Invoke();

    [RelayCommand]
    private void ActOther() => _shown?.OtherAction?.Invoke();

    [RelayCommand]
    private void Dismiss()
    {
        if (_shown is not null)
        {
            _dismissed.Add(_shown.Text);
            _shown.OnDismiss?.Invoke();
            Update();
        }
    }

    private void Update()
    {
        var lines = FindLines().ToList();
        _dismissed.IntersectWith(lines.Select(line => line.Text));
        _shown = lines.Find(line => !_dismissed.Contains(line.Text));
        IsWarning = _shown?.Severity == Severity.Warning;
        ActionText = _shown?.ActionText;
        OtherActionText = _shown?.OtherActionText;
        Text = _shown?.Text;
    }

    // The most important first.
    private IEnumerable<Line> FindLines()
    {
        var session = _services.Session;
        if (session is { State: SessionState.Failed, Failure: { } failure })
        {
            yield return new(failure, Severity.Warning, Texts.Common_TryAgain, session.Open);
        }

        if (_services.StartNote is { } note)
        {
            yield return new(note, Severity.Warning, Texts.Strip_OpenMicrophone, () => _services.NavigateTo(AppPage.Microphone));
        }

        if (BackupTexts.DescribeStart(_services.BackupReport) is { } restored)
        {
            yield return _services.BackupReport is { Restore: RestoreOutcome.Restored } report
                ? report.Parts.HasFlag(BackupParts.Settings)
                    ? new(restored, Severity.Information, Texts.Strip_OpenMicrophone, () => _services.NavigateTo(AppPage.Microphone))
                    : new(restored, Severity.Information)
                : new(restored, Severity.Warning);
        }

        if (_services.Settings.IsSaveFailing)
        {
            yield return new(
                _services.IsNextStartSilent ? Texts.Strip_SettingsNotSaved : Texts.Strip_SettingsNotSavedMicrophone,
                Severity.Warning,
                Texts.Common_TryAgain,
                _services.Settings.RetrySave);
        }

        if (session is { State: SessionState.Ready, EditObstacle: { } obstacle })
        {
            yield return new(obstacle, Severity.Warning);
        }

        if (session.IsSaveFailing)
        {
            yield return new(Texts.Strip_SoundsNotSaved, Severity.Warning);
        }

        // Before and during the setup, the setup itself says what is missing.
        var isSetUp = _services.Settings.Current.Setup.Completed && _services.Audio.Trial is null;
        var devices = isSetUp
            ? new[] { EndpointRole.Others, EndpointRole.Microphone, EndpointRole.Me }
                .Where(role => _services.Audio.GetStatus(role).Problem is not (EndpointProblem.NotSelected or EndpointProblem.VoiceSourceNone))
                .Select(role => (Role: role, Advice: _services.Audio.GetAdvice(role)))
                .ToList()
            : [];
        foreach (var (role, advice) in devices.Where(device => device.Advice.Severity == Severity.Warning))
        {
            yield return new(advice.Text, Severity.Warning, advice.ActionText, () => _services.Do(role, advice.Action));
        }

        if (isSetUp && _services.Audio.IsMicrophoneOn && _services.VoiceChanging.IsOn && _services.VoiceChanging.State.NeedsUser())
        {
            yield return new(Texts.Strip_VoiceChanger, Severity.Warning, Texts.Strip_OpenMicrophone, () => _services.NavigateTo(AppPage.Microphone));
        }

        if (session.OpenNote is { } openNote)
        {
            yield return new(openNote, Severity.Warning);
        }

        foreach (var (role, advice) in devices.Where(device => device.Advice.Severity == Severity.Information))
        {
            yield return new(advice.Text, Severity.Information, advice.ActionText, () => _services.Do(role, advice.Action));
        }

        if (_services.Updates is { } updates && FindUpdateLine(updates) is { } line)
        {
            yield return line;
        }

        if (_services.Hotkeys is { IsPaused: true, HasAny: true } hotkeys)
        {
            yield return new(Texts.Strip_HotkeysOff, Severity.Information, Texts.Strip_TurnOn, () => hotkeys.IsPaused = false);
        }
    }

    private Line? FindUpdateLine(UpdateCoordinator updates)
    {
        var settings = _services.Settings.Current;
        if (settings.Updates.Mode is null)
        {
            // The setup asks it too, so not before or during that. And settings that could not be opened may well
            // hold an answer.
            var canAsk = settings.Setup.Completed && _services.Audio.Trial is null && _services.Settings.LoadProblem != SettingsLoadProblem.NotOpened;
            return canAsk
                ? new(Texts.Updates_Question, Severity.Information, Texts.Common_Yes, () => Answer(UpdateMode.Notify))
                {
                    OtherActionText = Texts.Common_No,
                    OtherAction = () => Answer(UpdateMode.Off),
                }
                : null;
        }

        var state = updates.State;
        if ((state.Ready ?? state.Available) is not { } update || update.Version == settings.Updates.HiddenVersion)
        {
            return null;
        }

        Line? line = null;
        if (state.Ready is not null)
        {
            line = new(UpdateText.Ready(update), Severity.Information);
        }
        else if (settings.Updates.Mode == UpdateMode.Notify && state.Download != UpdateProgress.Running)
        {
            line = state.Download == UpdateProgress.Failed
                ? new(UpdateText.DownloadFailed(update), Severity.Information, Texts.Common_TryAgain, updates.Download)
                : new(UpdateText.Available(update, updates.CurrentVersion), Severity.Information, Texts.Updates_Download, updates.Download);
        }

        return line is null ? null : line with { OnDismiss = () => SaveUpdates(settings => settings with { HiddenVersion = update.Version }) };
    }

    private void Answer(UpdateMode mode) => SaveUpdates(settings => settings with { Mode = mode });

    private void SaveUpdates(Func<UpdateSettings, UpdateSettings> change) =>
        _services.Settings.Save(settings => settings with { Updates = change(settings.Updates) });

    private sealed record Line(string Text, Severity Severity, string? ActionText = null, Action? Action = null)
    {
        public string? OtherActionText { get; init; }

        public Action? OtherAction { get; init; }

        /// <summary>Gets what else to do when the user puts the line away.</summary>
        public Action? OnDismiss { get; init; }
    }
}
