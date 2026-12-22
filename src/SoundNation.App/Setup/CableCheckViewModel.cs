using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;

namespace SoundNation.App.Setup;

/// <summary>
/// Runs a route test; see <see cref="CableRouteTest.RunAsync"/>.
/// </summary>
internal delegate Task<CableRouteResult> CableRouteRunner(
    AudioDeviceInfo others, IReadOnlyList<AudioDeviceInfo> devices, AudioDeviceInfo? chosenEnd, CancellationToken cancellationToken);

/// <summary>
/// The test that others can hear the sounds, in words. The setup and the Devices page both show it.
/// </summary>
/// <remarks>
/// It listens to a recording device only after the button was pressed, and by itself only to the end of a known cable. For
/// anything else, which may be a headset with a real microphone, the user picks the device first.
/// </remarks>
internal sealed partial class CableCheckViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _running;

    public CableCheckViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        End = new(OnEndChanged);
        Run = new CableRouteTest(services.Engine).RunAsync;
    }

    /// <summary>Raised when the test starts, before the engine needs the device for others, and when it ends.</summary>
    public event EventHandler? RunningChanged;

    /// <summary>Gets the list to pick the other end from, when SoundNation does not know it.</summary>
    public DevicePick End { get; }

    /// <summary>Gets the device others hear, or <see langword="null"/> when there is nothing to test.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsEnd), nameof(EndNameOrDescription), nameof(ToneText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial AudioDeviceInfo? Others { get; private set; }

    /// <summary>Gets the other end of a known cable.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsEnd), nameof(EndName), nameof(EndNameOrDescription), nameof(ToneText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial AudioDeviceInfo? KnownEnd { get; private set; }

    /// <summary>Gets a value indicating whether the user has to pick the other end.</summary>
    public bool NeedsEnd => Others is not null && KnownEnd is null;

    /// <summary>
    /// Gets the name of a known cable's other end, which is the microphone to choose in Discord or a game. Not one that
    /// the user picked for the test: it may be a real microphone, which SoundNation could not mute there.
    /// </summary>
    public string? EndName => KnownEnd?.Name;

    /// <summary>Gets <see cref="EndName"/>, or what to look for while it is not known.</summary>
    public string? EndNameOrDescription => EndName ?? (Others is null ? null : $"The recording end of {Others.Name}");

    /// <summary>Gets what the test does, before it is run.</summary>
    public string ToneText => NeedsEnd
        ? $"SoundNation plays a short, quiet tone on {Others!.Name} and listens for it at the other end. Anyone listening there hears the tone."
        : "SoundNation plays a short, quiet tone into the cable and listens for it at the other end. If you are in a call, people hear the tone. You do not.";

    /// <summary>Gets a value indicating whether the test runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPick))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>Gets a value indicating whether another device can be picked: not during the test.</summary>
    public bool CanPick => !IsRunning;

    /// <summary>Gets what came of the test, or what it does now.</summary>
    [ObservableProperty]
    public partial string? Text { get; private set; }

    /// <summary>Gets a value indicating whether the tone was heard.</summary>
    [ObservableProperty]
    public partial bool IsHeard { get; private set; }

    /// <summary>Gets a value indicating whether the test ended without the tone.</summary>
    [ObservableProperty]
    public partial bool IsFailed { get; private set; }

    /// <summary>Gets a value indicating whether Windows' privacy settings are in the way.</summary>
    [ObservableProperty]
    public partial bool IsAccessDenied { get; private set; }

    /// <summary>Gets or sets what runs the test. Tests of the app set their own, so that none opens a device.</summary>
    internal CableRouteRunner Run { get; set; }

    /// <summary>
    /// Shows the devices there are now. A test of another device ends.
    /// </summary>
    /// <param name="others">The device others hear, or <see langword="null"/> for none.</param>
    public void Refresh(AudioDeviceInfo? others)
    {
        if (!DevicePick.IsSame(others?.Id, Others?.Id))
        {
            Cancel();
            End.Reset(null);
        }

        Others = others;
        KnownEnd = others is null ? null : KnownCables.FindRecordingEnd(others, _services.Devices.Recording);
        End.Refresh(_services.Devices.Recording);
    }

    /// <summary>
    /// Ends the test at once, with its tone and its recording, and forgets its result.
    /// </summary>
    [RelayCommand]
    public void Cancel()
    {
        var running = _running;
        _running = null;
        Show(null);
        running?.Cancel();
        SetRunning(false);
    }

    private bool CanStart() => !IsRunning && Others is not null && (KnownEnd ?? End.Device) is not null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (Others is not { } others)
        {
            return;
        }

        if (!TestChime.IsLoudEnough(_services.Audio, AudioOutputs.Others))
        {
            Show("Your sounds are turned down for others, so the tone would be too quiet. Turn up \"Others\" on the Soundboard page, then try again.", isFailed: true);
            return;
        }

        var chosenEnd = KnownEnd is null ? End.Device : null;
        var endName = (KnownEnd ?? chosenEnd)?.Name ?? "the other end";
        using var running = new CancellationTokenSource();
        _running = running;
        Show("Playing a quiet tone and listening for it...");
        SetRunning(true);
        CableRouteResult result;
        try
        {
            IReadOnlyList<AudioDeviceInfo> devices = [.. _services.Devices.Playback, .. _services.Devices.Recording];
            result = await Run(others, devices, chosenEnd, running.Token);
        }
        catch (OperationCanceledException)
        {
            result = new(CableRouteOutcome.DevicesChanged);
        }
        catch (Exception)
        {
            // Whatever it was, nobody knows now whether the cable works.
            result = new(CableRouteOutcome.CouldNotRecord, EndpointProblem.OpenFailed);
        }

        // Not one that was cancelled meanwhile, also when a new one runs already.
        if (_running == running)
        {
            _running = null;
            SetRunning(false);
            Show(Describe(result, others, endName, chosenEnd is not null), result.Outcome == CableRouteOutcome.Heard, result.Outcome != CableRouteOutcome.Heard);
            IsAccessDenied = result is { Outcome: CableRouteOutcome.CouldNotRecord, Problem: EndpointProblem.AccessDenied };
        }
    }

    [RelayCommand]
    private void OpenPrivacySettings() => _services.Do(EndpointRole.Microphone, EndpointAction.OpenPrivacySettings);

    private static string Describe(CableRouteResult result, AudioDeviceInfo others, string end, bool isChosenEnd) => result.Outcome switch
    {
        CableRouteOutcome.Heard when isChosenEnd =>
            $"The tone came out at {end}. If that is your virtual cable and not a real microphone, choose it in Discord or your game.",
        CableRouteOutcome.Heard => "It works. The tone came out at the other end.",
        CableRouteOutcome.Silent when isChosenEnd => $"The tone did not arrive. {end} is probably not the other end of {others.Name}. Choose another one and try again.",
        CableRouteOutcome.Silent => $"The tone did not arrive. In Windows' sound settings, check that {others.Name} and {end} are not muted or turned down, then try again.",
        CableRouteOutcome.OtherEndNotFound => "The other end of this device was not found. Choose it from the list.",
        CableRouteOutcome.CouldNotRecord => result.Problem switch
        {
            EndpointProblem.AccessDenied => $"Windows does not let SoundNation listen to {end}. Turn on microphone access for desktop apps, then try again.",
            EndpointProblem.InUseExclusive => $"Another program uses {end} for itself alone. Close that program, then try again.",
            _ => $"SoundNation could not listen to {end}, so it does not know whether the cable works. Try again.",
        },
        CableRouteOutcome.OthersNotRunning when result.Problem is not (EndpointProblem.None or EndpointProblem.NotSelected) =>
            EndpointAdvice.For(new() { Role = EndpointRole.Others, State = EndpointState.Failed, Problem = result.Problem, DeviceName = others.Name }).Text,
        CableRouteOutcome.OthersNotRunning => $"{others.Name} is not ready. Try again in a moment.",
        _ => "A device changed during the test, so it stopped. Try again.",
    };

    private void Show(string? text, bool isHeard = false, bool isFailed = false)
    {
        Text = text;
        IsHeard = isHeard;
        IsFailed = isFailed;
        IsAccessDenied = false;
    }

    private void SetRunning(bool isRunning)
    {
        if (IsRunning != isRunning)
        {
            IsRunning = isRunning;
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnEndChanged()
    {
        // What was said about another device does not hold for this one.
        if (NeedsEnd)
        {
            Cancel();
        }

        StartCommand.NotifyCanExecuteChanged();
    }
}
