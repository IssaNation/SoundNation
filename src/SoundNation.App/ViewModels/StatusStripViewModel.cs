using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Backups;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Backups;

namespace SoundNation.App.ViewModels;

/// <summary>
/// The line under the title bar that shows only when something needs the user: the most important thing,
/// with at most one button.
/// </summary>
internal sealed partial class StatusStripViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly UiRefresh _refresh;

    // What the user has put away. It comes back only after it was gone.
    private readonly HashSet<string> _dismissed = [];
    private Action? _action;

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

    /// <summary>Gets a value indicating whether there is a strip.</summary>
    public bool IsVisible => Text is not null;

    public void Dispose()
    {
        _services.Audio.StatusChanged -= OnChanged;
        _services.Audio.Changed -= OnChanged;
        _services.Session.StateChanged -= OnChanged;
        _services.Settings.SaveEnded -= OnSaveEnded;
        _services.Hotkeys.Changed -= OnChanged;
        _refresh.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e) => _refresh.Request();

    private void OnSaveEnded(object? sender, Exception? error) => _refresh.Request();

    [RelayCommand]
    private void Act() => _action?.Invoke();

    [RelayCommand]
    private void Dismiss()
    {
        if (Text is not null)
        {
            _dismissed.Add(Text);
            Update();
        }
    }

    private void Update()
    {
        var lines = FindLines().ToList();
        _dismissed.IntersectWith(lines.Select(line => line.Text));
        var shown = lines.Find(line => !_dismissed.Contains(line.Text));
        _action = shown?.Action;
        IsWarning = shown?.Severity == Severity.Warning;
        ActionText = shown?.ActionText;
        Text = shown?.Text;
    }

    // The most important first.
    private IEnumerable<Line> FindLines()
    {
        var session = _services.Session;
        if (session is { State: SessionState.Failed, Failure: { } failure })
        {
            yield return new(failure, Severity.Warning, "Try again", session.Open);
        }

        if (_services.StartNote is { } note)
        {
            yield return new(note, Severity.Warning, "Open Microphone", () => _services.NavigateTo(AppPage.Microphone));
        }

        if (BackupTexts.DescribeStart(_services.BackupReport) is { } restored)
        {
            yield return _services.BackupReport is { Restore: RestoreOutcome.Restored } report
                ? report.Parts.HasFlag(BackupParts.Settings)
                    ? new(restored, Severity.Information, "Open Microphone", () => _services.NavigateTo(AppPage.Microphone))
                    : new(restored, Severity.Information)
                : new(restored, Severity.Warning);
        }

        if (_services.Settings.IsSaveFailing)
        {
            yield return new(
                "Your settings could not be saved. A microphone that is muted or off now stays silent at the next start.",
                Severity.Warning,
                "Try again",
                _services.Settings.RetrySave);
        }

        if (session is { State: SessionState.Ready, EditObstacle: { } obstacle })
        {
            yield return new(obstacle, Severity.Warning);
        }

        if (session.IsSaveFailing)
        {
            yield return new("Your last changes to your sounds could not be saved. SoundNation keeps trying.", Severity.Warning);
        }

        // Before and during the setup, the setup itself says what is missing.
        var devices = _services.Settings.Current.Setup.Completed && _services.Audio.Trial is null
            ? new[] { EndpointRole.Others, EndpointRole.Microphone, EndpointRole.Me }
                .Where(role => _services.Audio.GetStatus(role).Problem is not (EndpointProblem.NotSelected or EndpointProblem.VoiceSourceNone))
                .Select(role => (Role: role, Advice: _services.Audio.GetAdvice(role)))
                .ToList()
            : [];
        foreach (var (role, advice) in devices.Where(device => device.Advice.Severity == Severity.Warning))
        {
            yield return new(advice.Text, Severity.Warning, advice.ActionText, () => _services.Do(role, advice.Action));
        }

        if (session.OpenNote is { } openNote)
        {
            yield return new(openNote, Severity.Warning);
        }

        foreach (var (role, advice) in devices.Where(device => device.Advice.Severity == Severity.Information))
        {
            yield return new(advice.Text, Severity.Information, advice.ActionText, () => _services.Do(role, advice.Action));
        }

        if (_services.Hotkeys is { IsPaused: true, HasAny: true } hotkeys)
        {
            yield return new("Hotkeys are off.", Severity.Information, "Turn on", () => hotkeys.IsPaused = false);
        }
    }

    private sealed record Line(string Text, Severity Severity, string? ActionText = null, Action? Action = null);
}
