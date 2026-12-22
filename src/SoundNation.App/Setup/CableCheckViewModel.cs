using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Localization;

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
    public string? EndNameOrDescription => EndName ?? (Others is null ? null : Texts.Cable_EndOf.With(Others.Name));

    /// <summary>Gets what the test does, before it is run.</summary>
    public string ToneText => NeedsEnd
        ? Texts.Cable_ToneUnknown.With(Others!.Name)
        : Texts.Cable_Tone;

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
        if (Others is not { } others || (KnownEnd ?? End.Device) is not { } end)
        {
            return;
        }

        if (!TestChime.IsLoudEnough(_services.Audio, AudioOutputs.Others))
        {
            Show(Texts.Cable_TooQuiet, isFailed: true);
            return;
        }

        var chosenEnd = KnownEnd is null ? End.Device : null;
        using var running = new CancellationTokenSource();
        _running = running;
        Show(Texts.Cable_Running);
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
            Show(Describe(result, others, end.Name, chosenEnd is not null), result.Outcome == CableRouteOutcome.Heard, result.Outcome != CableRouteOutcome.Heard);
            IsAccessDenied = result is { Outcome: CableRouteOutcome.CouldNotRecord, Problem: EndpointProblem.AccessDenied };
        }
    }

    [RelayCommand]
    private void OpenPrivacySettings() => _services.Do(EndpointRole.Microphone, EndpointAction.OpenPrivacySettings);

    private static string Describe(CableRouteResult result, AudioDeviceInfo others, string end, bool isChosenEnd) => result.Outcome switch
    {
        CableRouteOutcome.Heard when isChosenEnd =>
            Texts.Cable_HeardAtChosen.With(end),
        CableRouteOutcome.Heard => Texts.Cable_Heard,
        CableRouteOutcome.Silent when isChosenEnd => Texts.Cable_SilentAtChosen.With(end, others.Name),
        CableRouteOutcome.Silent => Texts.Cable_Silent.With(others.Name, end),
        CableRouteOutcome.OtherEndNotFound => Texts.Cable_EndNotFound,
        CableRouteOutcome.CouldNotRecord => result.Problem switch
        {
            EndpointProblem.AccessDenied => Texts.Cable_AccessDenied.With(end),
            EndpointProblem.InUseExclusive => Texts.Cable_InUse.With(end),
            _ => Texts.Cable_NotRecorded.With(end),
        },
        CableRouteOutcome.OthersNotRunning when result.Problem is not (EndpointProblem.None or EndpointProblem.NotSelected) =>
            EndpointAdvice.For(new() { Role = EndpointRole.Others, State = EndpointState.Failed, Problem = result.Problem, DeviceName = others.Name }).Text,
        CableRouteOutcome.OthersNotRunning => Texts.Cable_NotReady.With(others.Name),
        _ => Texts.Cable_DevicesChanged,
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
