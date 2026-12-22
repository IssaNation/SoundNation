using NAudio.CoreAudioApi;
using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Endpoints;
using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio;

/// <summary>
/// Proves that what others are meant to hear comes out at the other end of the virtual cable: it plays a quiet
/// tone of one second to others only, and listens for it at the cable's recording end.
/// </summary>
/// <remarks>
/// <para><b>What it records from.</b> A headset looks to Windows like a cable, and its recording end is a real
/// microphone. So on its own the test records only from <see cref="KnownCables.FindRecordingEnd"/>. For every other
/// device it records nothing until the user has chosen the recording end.</para>
/// <para>What it records is only measured as it comes in, and neither kept nor saved. It never changes a Windows
/// setting. People in a call hear the tone, so tell the user before.</para>
/// <para>The test ends by itself: every wait has a limit, and a change to either device stops it.</para>
/// </remarks>
public sealed class CableRouteTest
{
    // Two tones at once, which music or speech hardly ever holds steadily. Multiples of 10 Hz, for the analyzer.
    internal const int FirstToneHz = 1230;
    internal const int SecondToneHz = 1870;

    /// <summary>The peak level of the two tones together, in dBFS.</summary>
    internal const double ToneDbfs = -30;

    // Quieter than this it does not count as heard. The cable's volume in Windows, and the sounds' level for
    // others, may take away 30 dB.
    private const double MinToneDbfs = ToneDbfs - 6 - 30;

    // How much louder each tone must be than what the cable held at its frequency before.
    private const double MinRiseDb = 10;

    // The two leave at the same level, so they arrive alike.
    private const double MaxDifferenceDb = 10;

    // Blocks of 100 ms that hold the tone, after the few that the analyzer leaves out.
    private const int MinBlocks = 3;

    internal static readonly TimeSpan ToneDuration = TimeSpan.FromSeconds(1);

    // For each call into a driver, as in the engine.
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(500);

    // The tone, and what a slow cable may hold back.
    private static readonly TimeSpan ListenLimit = ToneDuration + TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RecordBuffer = TimeSpan.FromMilliseconds(100);

    private readonly IAudioEngine _engine;
    private readonly Func<IEndpointSystem> _createSystem;
    private readonly TimeProvider _time;

    /// <summary>
    /// Creates the test. Nothing is opened before <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="engine">The engine whose others output is tested.</param>
    public CableRouteTest(IAudioEngine engine)
        : this(engine, static () => new WasapiEndpointSystem(), TimeProvider.System)
    {
    }

    internal CableRouteTest(IAudioEngine engine, Func<IEndpointSystem> createSystem, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(engine);

        _engine = engine;
        _createSystem = createSystem;
        _time = time;
    }

    /// <summary>
    /// Runs the test. The engine must be using the device for others, or be about to.
    /// </summary>
    /// <param name="others">The device others hear.</param>
    /// <param name="devices">The PC's devices, to find the recording end in.</param>
    /// <param name="chosenEnd">The recording end the user has chosen for this test, or <see langword="null"/> to use only a known cable's.</param>
    /// <param name="cancellationToken">Stops the tone and the recording.</param>
    /// <returns>What came of it.</returns>
    /// <exception cref="OperationCanceledException">The test was cancelled. The recording has ended.</exception>
    public async Task<CableRouteResult> RunAsync(
        AudioDeviceInfo others,
        IReadOnlyList<AudioDeviceInfo> devices,
        AudioDeviceInfo? chosenEnd = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(devices);

        if ((chosenEnd ?? KnownCables.FindRecordingEnd(others, devices)) is not { } end)
        {
            return new(CableRouteOutcome.OtherEndNotFound);
        }

        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = new Run(others.Id, end.Id, chosenEnd is not null, changed);
        var system = _createSystem();
        EventHandler<EndpointStatus> onStatusChanged = (_, _) => run.OnStatusChanged(_engine.GetEndpointStatus(EndpointRole.Others));
        system.DeviceChanged += run.OnDeviceChanged;
        _engine.EndpointStatusChanged += onStatusChanged;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var testing = TestAsync(run, system, stop.Token);
            if (await Task.WhenAny(testing, changed.Task).ConfigureAwait(false) != testing)
            {
                // The tone and the recording have ended once this comes back.
                await stop.CancelAsync().ConfigureAwait(false);
                await Task.WhenAny(testing).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new(CableRouteOutcome.DevicesChanged);
            }

            return await testing.ConfigureAwait(false);
        }
        finally
        {
            _engine.EndpointStatusChanged -= onStatusChanged;
            system.DeviceChanged -= run.OnDeviceChanged;

            // Signing off from Windows' notifications waits for one that is being delivered.
            _ = Task.Run(system.Dispose, CancellationToken.None);
        }
    }

    private async Task<CableRouteResult> TestAsync(Run run, IEndpointSystem system, CancellationToken stop)
    {
        // Others first: if it does not run there is nothing to record.
        if (await WaitForOthersAsync(run, stop).ConfigureAwait(false) is { } notRunning)
        {
            return notRunning;
        }

        var recording = new Recording();
        ICaptureDevice? device = null;
        VoiceId voice = default;
        try
        {
            (device, var refusal) = await OpenAsync(run, system, recording, stop).ConfigureAwait(false);
            if (device is null)
            {
                return refusal;
            }

            // What the cable holds without the tone, because other programs may use it too.
            var before = recording.Listen();
            await Task.Delay(QuietTime, _time, stop).ConfigureAwait(false);
            var during = recording.Listen();
            var played = _engine.PlaySound(CreateTone(), new() { MeSend = 0, WithoutBoost = true });
            voice = played.Voice;
            if (!played.PlayingOn.HasFlag(AudioOutputs.Others))
            {
                return new(CableRouteOutcome.OthersNotRunning, _engine.GetEndpointStatus(EndpointRole.Others).Problem);
            }

            var started = _time.GetTimestamp();
            while (_time.GetElapsedTime(started) < ListenLimit)
            {
                await Task.Delay(Step, _time, stop).ConfigureAwait(false);
                if (recording.IsStopped)
                {
                    return FailedToRecord(recording.Error);
                }

                if (IsToneIn(during, before))
                {
                    return new(CableRouteOutcome.Heard);
                }
            }

            // Nothing at all came from the device, not even silence, so this says nothing about the cable.
            return new(during.FramesAnalyzed > 0 ? CableRouteOutcome.Silent : CableRouteOutcome.CouldNotRecord);
        }
        finally
        {
            if (voice != default)
            {
                _engine.StopSound(voice);
            }

            recording.End();
            if (device is not null)
            {
                await CloseAsync(device).ConfigureAwait(false);
            }
        }
    }

    // The setup selects the device just before the test, so it may still have to open.
    private async Task<CableRouteResult?> WaitForOthersAsync(Run run, CancellationToken stop)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            var status = _engine.GetEndpointStatus(EndpointRole.Others);
            var isTheOne = EndpointTarget.IsSameDevice(status.DeviceId, run.OthersId);
            if (isTheOne && status.State == EndpointState.Running)
            {
                // From here on, whatever else happens to it ends the test.
                run.OthersGeneration = status.Generation;
                return null;
            }

            if ((isTheOne && status.State is EndpointState.Waiting or EndpointState.Failed or EndpointState.Blocked)
                || _time.GetElapsedTime(started) >= OpenLimit)
            {
                return new(CableRouteOutcome.OthersNotRunning, isTheOne ? status.Problem : EndpointProblem.NotSelected);
            }

            await Task.Delay(Step, _time, stop).ConfigureAwait(false);
        }
    }

    private async Task<(ICaptureDevice? Device, CableRouteResult Refusal)> OpenAsync(
        Run run, IEndpointSystem system, Recording recording, CancellationToken stop)
    {
        // For a driver that answers only after the test has given up on it.
        var isGivenUp = false;
        var opening = TimeLimit.RunAsync(
            () =>
            {
                // Looked up again, now that changes are reported: the lists may be a moment old.
                if (!MayRecord(run, system))
                {
                    return (Device: null, IsAllowed: false);
                }

                ThrowIfUnwanted();
                var device = system.OpenCapture(run.EndId, RecordBuffer);
                try
                {
                    ThrowIfUnwanted();
                    device.Start(recording);
                    return (Device: (ICaptureDevice?)device, IsAllowed: true);
                }
                catch
                {
                    device.Dispose();
                    throw;
                }
            },
            CallLimit,
            _time,
            late => late.Device?.Dispose());
        try
        {
            var (completed, opened) = await opening.WaitAsync(stop).ConfigureAwait(false);
            if (!completed)
            {
                Volatile.Write(ref isGivenUp, true);
                return (null, new(CableRouteOutcome.CouldNotRecord, EndpointProblem.Unresponsive));
            }

            return (opened.Device, new(CableRouteOutcome.OtherEndNotFound));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Nobody waits any more, but a device that still opens must not stay open.
            _ = CloseWhenOpenedAsync();
            throw;
        }
        catch (Exception exception)
        {
            return (null, FailedToRecord(exception));
        }

        void ThrowIfUnwanted()
        {
            stop.ThrowIfCancellationRequested();
            if (Volatile.Read(ref isGivenUp))
            {
                throw new OperationCanceledException();
            }
        }

        async Task CloseWhenOpenedAsync()
        {
            try
            {
                (await opening.ConfigureAwait(false)).Result.Device?.Dispose();
            }
            catch (Exception)
            {
                // It did not open, or it closed with an error. Either way it is closed.
            }
        }
    }

    // The rule about headsets, on what Windows says now.
    private static bool MayRecord(Run run, IEndpointSystem system)
    {
        if (system.Describe(run.EndId)?.Device is not { Direction: AudioDeviceDirection.Capture } end)
        {
            return false;
        }

        return run.IsChosenByUser
            || (system.Describe(run.OthersId)?.Device is { } others && KnownCables.FindRecordingEnd(others, [end]) is not null);
    }

    private static CableRouteResult FailedToRecord(Exception? exception)
    {
        var problem = exception is null ? EndpointProblem.Lost : EndpointErrors.Classify(exception);
        return problem is EndpointProblem.Lost or EndpointProblem.NotPresent or EndpointProblem.NotFound
            ? new(CableRouteOutcome.DevicesChanged, problem)
            : new(CableRouteOutcome.CouldNotRecord, problem);
    }

    private async Task CloseAsync(ICaptureDevice device)
    {
        try
        {
            await TimeLimit.RunAsync(device.Dispose, CallLimit, _time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A device that went away can fail to close. The result does not depend on it.
        }
    }

    private static bool IsToneIn(ToneAnalyzer during, ToneAnalyzer before)
    {
        if (during.LevelBlocks < MinBlocks)
        {
            return false;
        }

        var first = during.ToneLevelDbfs(0);
        var second = during.ToneLevelDbfs(1);
        return Math.Min(first, second) >= MinToneDbfs
            && Math.Abs(first - second) <= MaxDifferenceDb
            && first >= before.ToneLevelDbfs(0) + MinRiseDb
            && second >= before.ToneLevelDbfs(1) + MinRiseDb;
    }

    private static SoundClip CreateTone()
    {
        var frames = AudioEngineFormat.ToFrames(ToneDuration) * AudioEngineFormat.ChannelCount;
        var samples = new float[frames];
        var second = new float[frames];
        var amplitude = ToneGenerator.DbfsToLinear(ToneDbfs) / 2;
        var phase = 0.0;
        ToneGenerator.FillSine(samples, FirstToneHz, amplitude, ref phase);
        phase = 0;
        ToneGenerator.FillSine(second, SecondToneHz, amplitude, ref phase);
        for (var i = 0; i < frames; i++)
        {
            samples[i] += second[i];
        }

        return SoundClip.FromInterleavedStereo(samples);
    }

    /// <summary>One run: its devices, and what is heard of them. The handlers come on any thread and return at once.</summary>
    private sealed class Run(string othersId, string endId, bool isChosenByUser, TaskCompletionSource changed)
    {
        // Of the opened device, or -1 before it runs.
        private long _othersGeneration = -1;

        public string OthersId => othersId;

        public string EndId => endId;

        public bool IsChosenByUser => isChosenByUser;

        public long OthersGeneration
        {
            set => Volatile.Write(ref _othersGeneration, value);
        }

        public void OnDeviceChanged(string id)
        {
            if (EndpointTarget.IsSameDevice(id, othersId) || EndpointTarget.IsSameDevice(id, endId))
            {
                changed.TrySetResult();
            }
        }

        // Takes the status as it is now. The engine reports each change a little later, so that it was being opened
        // can still come in once it runs. A device that was opened again meanwhile has another generation.
        public void OnStatusChanged(EndpointStatus now)
        {
            var generation = Volatile.Read(ref _othersGeneration);
            if (generation >= 0 && (now.State != EndpointState.Running || now.Generation != generation))
            {
                changed.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Measures what comes in, and keeps none of it. The packets come on the device's audio thread, where the
    /// real-time rules apply.
    /// </summary>
    private sealed class Recording : ICaptureCallback
    {
        private ToneAnalyzer? _analyzer;
        private Exception? _error;
        private volatile bool _isStopped;

        public bool IsStopped => _isStopped;

        public Exception? Error => _error;

        /// <summary>Measures into a new analyzer from now on.</summary>
        public ToneAnalyzer Listen()
        {
            var analyzer = new ToneAnalyzer([FirstToneHz, SecondToneHz]);
            Volatile.Write(ref _analyzer, analyzer);
            return analyzer;
        }

        /// <summary>Takes no more, also from a device that will not close.</summary>
        public void End() => Volatile.Write(ref _analyzer, null);

        public void OnPacket(ReadOnlySpan<float> interleaved, AudioClientBufferFlags flags, long devicePosition, long captureTime) =>
            Volatile.Read(ref _analyzer)?.Process(interleaved);

        public void OnStopped(Exception? exception)
        {
            _error = exception;
            _isStopped = true;
        }
    }
}
