using System.Runtime.InteropServices;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// Keeps one of the engine's devices open: it opens the selected device, notices when it goes away, and
/// opens it again when it is back.
/// </summary>
/// <remarks>
/// Each device has its own controller, and each controller is one loop that does one thing at a time. A
/// driver that hangs therefore holds up only its own device, and for no longer than five seconds: the call
/// is then abandoned, and what it may still return is thrown away. No error of a driver ends the loop.
/// <para>
/// The microphone's controller also checks whether the microphone and the others output are parts of one
/// device. That is apart from opening it: others hear nothing until the check has passed, but it is made
/// at once, without the time a burst of changes is given to settle, and it never opens anything by itself.
/// </para>
/// </remarks>
internal sealed class EndpointController
{
    /// <summary>How long a driver call may take.</summary>
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(5);

    /// <summary>Plugging in a headset causes a burst of changes; the controller acts once they have been quiet for this long.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    /// <summary>The longest that a burst of changes can put that off.</summary>
    public static readonly TimeSpan MaxSettle = TimeSpan.FromSeconds(2);

    /// <summary>How often an absent device is looked for even if Windows reports nothing.</summary>
    public static readonly TimeSpan AbsentCheck = TimeSpan.FromSeconds(60);

    // A stream that lasts no longer than this has not really recovered, so the retries go on slowing down.
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromSeconds(0.5),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    private readonly EndpointRole _role;
    private readonly IEndpointSystem _system;
    private readonly IEndpointHost _host;
    private readonly TimeProvider _time;
    private readonly AsyncSignal _signal;

    // Requests to the loop.
    private readonly Lock _gate = new();
    private EndpointTarget _target = EndpointTarget.Off;
    private List<TaskCompletionSource<EndpointStatus>> _waiting = [];
    private TaskCompletionSource<EndpointStatus>? _lastRequest;
    private bool _evaluateNow;
    private bool _forgetFailures;
    private long? _firstChangeAt;
    private long? _dueAt;
    private (long Generation, Exception? Exception)? _stopped;
    private bool _ending;
    private EndpointStatus _status;

    // What is known about the wanted microphone and others output, as they are now. The version goes up when
    // that is overtaken, with a check that is still under way.
    private PairCheck _pair;
    private long _pairVersion;
    private bool _checkPairNow;
    private long? _pairDueAt;

    // Touched only by the loop.
    private IEndpointStream? _stream;
    private EndpointTarget? _streamTarget;
    private long _generation;
    private long _openedAt;
    private int _failures;
    private int _pairFailures;

    public EndpointController(EndpointRole role, IEndpointSystem system, IEndpointHost host, TimeProvider time)
    {
        _role = role;
        _system = system;
        _host = host;
        _time = time;
        _signal = new AsyncSignal(time);
        _status = new EndpointStatus { Role = role, Since = time.GetUtcNow() };
        Completion = Task.Run(RunAsync);
    }

    /// <summary>Gets a task that ends after <see cref="End"/>, once the device is closed.</summary>
    public Task Completion { get; }

    public EndpointStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>Gets a value indicating whether the controller has nothing to do right now, for tests.</summary>
    public bool IsIdle => _signal.IsWaiting();

    /// <summary>Sets what the device should be.</summary>
    /// <param name="target">What is wanted.</param>
    /// <param name="retry">Whether to try again even if that is what was wanted before. A driver that hangs may cost a thread each time.</param>
    /// <returns>The status once the controller has acted on it: running, or not, and why.</returns>
    public Task<EndpointStatus> ApplyAsync(EndpointTarget target, bool retry = false)
    {
        var settled = new TaskCompletionSource<EndpointStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            var open = retry || !target.AsksTheSameAs(_target);
            var isNewPair = !target.IsSamePairAs(_target);
            _target = target;
            if (isNewPair)
            {
                ForgetPair();
            }

            if (!open && !isNewPair)
            {
                return _lastRequest is { Task.IsCompleted: false } last ? last.Task : Task.FromResult(_status);
            }

            _lastRequest = settled;
            _waiting.Add(settled);
            _checkPairNow = true;
            if (open)
            {
                // Not for a new others output alone: a microphone whose driver hangs is not tried again for it.
                _evaluateNow = true;
                _forgetFailures = true;
            }
        }

        _signal.Set();
        return settled.Task;
    }

    /// <summary>Tries again now, whatever the state.</summary>
    public void Retry()
    {
        lock (_gate)
        {
            _checkPairNow = true;
            _evaluateNow = true;
            _forgetFailures = true;
        }

        _signal.Set();
    }

    /// <summary>
    /// Checks the microphone and the others output once more, because Windows may know more about them now.
    /// </summary>
    /// <param name="forget">Whether what is known about them no longer counts, or stays valid until then.</param>
    public void CheckPair(bool forget = false)
    {
        lock (_gate)
        {
            if (forget)
            {
                ForgetPair();
            }

            _checkPairNow = true;
        }

        _signal.Set();
    }

    /// <summary>
    /// Checks whether this microphone may be heard on this others output. That takes a check of both that
    /// is still up to date, for exactly the devices that are wanted now; while there is none, it may not.
    /// </summary>
    public bool MayFeed(string microphoneId, string othersId)
    {
        lock (_gate)
        {
            return _pair == PairCheck.Safe && _target.IsPair(microphoneId, othersId);
        }
    }

    /// <summary>Takes a device change from Windows. Called on Windows' own thread, so it only makes a note.</summary>
    public void OnDeviceChanged(string deviceId)
    {
        lock (_gate)
        {
            var isDevice = EndpointTarget.IsSameDevice(deviceId, _target.Device.DeviceId);
            if (_target.Device.IsNone || (!isDevice && !EndpointTarget.IsSameDevice(deviceId, _target.OthersId)))
            {
                return;
            }

            // The others output matters to the microphone too: either may have a new name.
            ForgetPair();
            _checkPairNow = true;
            if (isDevice || _status.State is EndpointState.Running or EndpointState.Blocked)
            {
                var now = Now();
                _firstChangeAt ??= now;
                _dueAt = Math.Min(now + Settle.Ticks, _firstChangeAt.Value + MaxSettle.Ticks);
                _forgetFailures = true;
            }
        }

        _signal.Set();
    }

    /// <summary>Closes the device and ends the loop.</summary>
    public void End()
    {
        lock (_gate)
        {
            _target = EndpointTarget.Off;
            _ending = true;
            _evaluateNow = true;
        }

        _signal.Set();
    }

    private long Now() => AudioClock.Now(_time);

    // Under _gate.
    private void ForgetPair()
    {
        _pair = PairCheck.Unchecked;
        _pairVersion++;
    }

    private async Task RunAsync()
    {
        while (true)
        {
            EndpointTarget target;
            List<TaskCompletionSource<EndpointStatus>> settled = [];
            (long Generation, Exception? Exception)? stopped;
            bool evaluate;
            bool checkPair;
            long pairVersion;
            bool ending;
            lock (_gate)
            {
                target = _target;
                ending = _ending;
                stopped = _stopped;
                _stopped = null;

                // Without an others output there is no loop any more, and no check that would say so.
                evaluate = _evaluateNow || Now() >= _dueAt || (!target.HasPair && _status.Problem == EndpointProblem.FeedbackLoop);

                // A check that got no answer may have cost a thread. It is made again only when asked for.
                checkPair = target.HasPair && (_checkPairNow || Now() >= _pairDueAt || (evaluate && _pair != PairCheck.NoAnswer));
                pairVersion = _pairVersion;
                _pairFailures = _checkPairNow ? 0 : _pairFailures;
                _checkPairNow = false;
                _pairDueAt = null;
                (settled, _waiting) = (_waiting, settled);
                if (evaluate)
                {
                    _evaluateNow = false;
                    _dueAt = null;
                    _firstChangeAt = null;
                    if (_forgetFailures)
                    {
                        _forgetFailures = false;
                        _failures = 0;
                    }
                }
            }

            if (stopped is { } stop && stop.Generation == _generation && _stream is not null)
            {
                await LoseAsync(target, stop.Exception).ConfigureAwait(false);
            }

            if (checkPair)
            {
                evaluate |= await CheckPairAsync(target, pairVersion).ConfigureAwait(false);
            }

            if (evaluate && !await EvaluateAsync(target).ConfigureAwait(false))
            {
                // A change has overtaken the check of the pair. It is made again first.
                lock (_gate)
                {
                    _checkPairNow = true;
                    _evaluateNow = true;
                    _waiting.InsertRange(0, settled);
                }

                continue;
            }

            UpdateRunningProblem(target);
            foreach (var waiter in settled)
            {
                waiter.SetResult(Status);
            }

            if (ending)
            {
                return;
            }

            TimeSpan? wait;
            lock (_gate)
            {
                var due = Math.Min(_dueAt ?? long.MaxValue, _pairDueAt ?? long.MaxValue);
                wait = due == long.MaxValue ? null : TimeSpan.FromTicks(due - Now());
            }

            await _signal.WaitAsync(wait).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asks Windows whether the microphone and the others output are parts of one device, and passes the answer on.
    /// </summary>
    /// <returns>Whether the microphone has to be closed or can be opened now because of it.</returns>
    private async Task<bool> CheckPairAsync(EndpointTarget target, long version)
    {
        PairCheck answer;
        try
        {
            // An answer that comes too late is not used, but it shows that asking again makes sense.
            var (completed, result) = await TimeLimit.RunAsync(
                () => ExaminePair(target), CallLimit, _time, onLateResult: _ => CheckPair()).ConfigureAwait(false);
            answer = completed ? result : PairCheck.NoAnswer;
        }
        catch (Exception)
        {
            answer = PairCheck.Unknown;
        }

        bool evaluate;
        lock (_gate)
        {
            if (_pairVersion != version)
            {
                // A change has overtaken the answer, and asked for the next check.
                return false;
            }

            _pair = answer;
            _pairFailures = answer == PairCheck.Unknown ? _pairFailures + 1 : 0;

            // A change that has to settle first is looked at after that.
            evaluate = _dueAt is null
                && (answer == PairCheck.Loop ? _stream is not null : _status.Problem == EndpointProblem.FeedbackLoop);
        }

        _host.OnFeedbackChecked();
        return evaluate;
    }

    // Reads properties only; opens nothing. The others output counts even while it is absent: its name is
    // still known, and it may come back. A device that Windows cannot describe, or has no name for, could be
    // anything.
    private PairCheck ExaminePair(EndpointTarget target)
    {
        var deviceId = target.Device.DeviceId!;
        var othersId = target.OthersId!;
        if (target.AllowedPair?.Is(deviceId, othersId) == true)
        {
            return PairCheck.Safe;
        }

        return _system.Describe(deviceId) is { HasDeviceName: true } device && _system.Describe(othersId) is { HasDeviceName: true } others
            ? device.IsSameDeviceAs(others) ? PairCheck.Loop : PairCheck.Safe
            : PairCheck.Unknown;
    }

    // Says whether others can hear a running microphone, and plans the next check if they cannot.
    private void UpdateRunningProblem(EndpointTarget target)
    {
        EndpointStatus status;
        lock (_gate)
        {
            if (_stream is null || _status.State != EndpointState.Running)
            {
                return;
            }

            if (_pair == PairCheck.Unknown && target.HasPair)
            {
                _pairDueAt ??= Now() + BackoffFor(_pairFailures).Ticks;
            }

            status = _status with { Problem = RunningProblem(target), NextRetryAt = ToTime(_pairDueAt) };
            if (status with { NextRetryAt = null } == _status with { NextRetryAt = null })
            {
                _status = status;
                return;
            }

            status = status with { Since = _time.GetUtcNow() };
            _status = status;
        }

        _host.OnStatusChanged(status, EndpointChange.None);
    }

    // Under _gate. While a check is still to come, the last word stands.
    private EndpointProblem RunningProblem(EndpointTarget target) => _pair switch
    {
        _ when !target.HasPair => EndpointProblem.None,
        PairCheck.Unknown or PairCheck.NoAnswer => EndpointProblem.FeedbackUnchecked,
        PairCheck.Unchecked when _status.State == EndpointState.Running => _status.Problem,
        _ => EndpointProblem.None,
    };

    private DateTimeOffset? ToTime(long? due) => due is { } at ? _time.GetUtcNow() + TimeSpan.FromTicks(at - Now()) : null;

    /// <summary>Compares what is wanted with what is there, and closes and opens as needed.</summary>
    /// <returns>
    /// <see langword="false"/> when the microphone would have to be opened, and nothing is known about whether it
    /// may be. Nothing has been done then.
    /// </returns>
    private async Task<bool> EvaluateAsync(EndpointTarget target)
    {
        if (target.Device.DeviceId is null)
        {
            await CloseAsync().ConfigureAwait(false);
            SetStatus(target, null, EndpointState.Off, target.OffReason);
            return true;
        }

        if (target.Refusal != EndpointProblem.None)
        {
            await CloseAsync().ConfigureAwait(false);
            SetStatus(target, null, EndpointState.Blocked, target.Refusal);
            return true;
        }

        var keep = _stream is not null && _streamTarget!.OpensSameStreamAs(target);
        EndpointDescription? description;
        EndpointProblem problem;
        try
        {
            var (completed, result) = await TimeLimit.RunAsync(() => Examine(target), CallLimit, _time).ConfigureAwait(false);
            (description, problem) = completed ? result : (null, EndpointProblem.Unresponsive);
        }
        catch (Exception exception)
        {
            if (keep)
            {
                // The stream still runs, and says so itself if it ends. Look again soon.
                RetryAfter(BackoffFor(++_failures));
            }
            else
            {
                await CloseAsync().ConfigureAwait(false);
                Fail(target, null, exception);
            }

            return true;
        }

        if (problem is EndpointProblem.None or EndpointProblem.NotPresent)
        {
            // Read once, so that a change that comes now cannot turn a refusal into nothing known.
            var pair = Pair;
            if (pair == PairCheck.Loop)
            {
                problem = EndpointProblem.FeedbackLoop;
            }
            else if (pair == PairCheck.Unchecked && target.HasPair && !keep)
            {
                return false;
            }
        }

        if (keep && problem is EndpointProblem.None or EndpointProblem.Unresponsive)
        {
            // Nothing to change. If Windows took the stream away, the stream itself reports it.
            SetRunning(target, description ?? _stream!.Description);
            return true;
        }

        await CloseAsync().ConfigureAwait(false);
        switch (problem)
        {
            case EndpointProblem.None:
                // Looking at a device can take a slow driver seconds. If something else was asked for meanwhile,
                // that is what comes next.
                if (IsStillWanted(target))
                {
                    await OpenAsync(target, description!).ConfigureAwait(false);
                }

                break;
            case EndpointProblem.Unresponsive:
                // Not tried again by itself: each try could leave another thread stuck in the driver.
                SetStatus(target, null, EndpointState.Failed, problem, change: EndpointChange.OpenFailed);
                break;
            case EndpointProblem.NotFound or EndpointProblem.NotPresent:
                RetryAfter(AbsentCheck);
                SetStatus(target, description, EndpointState.Waiting, problem);
                break;
            default:
                SetStatus(target, description, EndpointState.Blocked, problem);
                break;
        }

        return true;
    }

    private PairCheck Pair
    {
        get
        {
            lock (_gate)
            {
                return _pair;
            }
        }
    }

    private bool IsStillWanted(EndpointTarget target)
    {
        lock (_gate)
        {
            return target.OpensSameStreamAs(_target);
        }
    }

    // Reads properties only; opens nothing.
    private (EndpointDescription? Description, EndpointProblem Problem) Examine(EndpointTarget target)
    {
        var deviceId = target.Device.DeviceId!;
        if (_system.Describe(deviceId) is not { } description)
        {
            return (null, EndpointProblem.NotFound);
        }

        var direction = _role == EndpointRole.Microphone ? AudioDeviceDirection.Capture : AudioDeviceDirection.Render;
        if (description.Device.Direction != direction)
        {
            return (description, EndpointProblem.WrongDirection);
        }

        return (description, description.IsActive ? EndpointProblem.None : EndpointProblem.NotPresent);
    }

    private async Task OpenAsync(EndpointTarget target, EndpointDescription description)
    {
        var generation = ++_generation;
        var isGivenUp = false;
        SetStatus(target, description, EndpointState.Opening, EndpointProblem.None);
        try
        {
            var (completed, stream) = await TimeLimit.RunAsync(
                () => _host.Open(
                    _role,
                    description,
                    target,
                    () => !Volatile.Read(ref isGivenUp) && IsStillWanted(target),
                    exception => OnStreamStopped(generation, exception)),
                CallLimit,
                _time,
                onLateResult: static late => late.Dispose()).ConfigureAwait(false);
            if (!completed)
            {
                Volatile.Write(ref isGivenUp, true);
                SetStatus(target, description, EndpointState.Failed, EndpointProblem.Unresponsive, change: EndpointChange.OpenFailed);
                return;
            }

            if (!IsStillWanted(target))
            {
                // Something else was asked for while this one was opening, and that is what comes next.
                await DisposeAsync(stream!).ConfigureAwait(false);
                return;
            }

            _stream = stream;
            _streamTarget = target;
            _openedAt = Now();
            _host.Publish(_role, stream!);
            SetRunning(target, description, EndpointChange.Opened);
        }
        catch (OperationCanceledException) when (!IsStillWanted(target))
        {
            // It was not started, because something else was asked for.
        }
        catch (Exception exception)
        {
            Fail(target, description, exception, EndpointChange.OpenFailed);
        }
    }

    private void OnStreamStopped(long generation, Exception? exception)
    {
        lock (_gate)
        {
            // A stream that was given up may report its end long after the next one was opened.
            if (_stopped is null || _stopped.Value.Generation < generation)
            {
                _stopped = (generation, exception);
            }
        }

        _signal.Set();
    }

    private async Task LoseAsync(EndpointTarget target, Exception? exception)
    {
        var description = _stream!.Description;
        var stable = Now() - _openedAt >= StableAfter.Ticks;
        await CloseAsync().ConfigureAwait(false);

        // An error that is not Windows' comes from our own code on the audio thread.
        var internalFault = exception is not null and not ExternalException and not UnauthorizedAccessException;
        _failures = stable ? 0 : _failures + 1;
        RetryAfter(stable ? Settle : BackoffFor(_failures));
        SetStatus(
            target,
            description,
            internalFault ? EndpointState.Failed : EndpointState.Waiting,
            internalFault ? EndpointProblem.Internal : EndpointProblem.Lost,
            exception,
            EndpointChange.Lost);
    }

    private void Fail(EndpointTarget target, EndpointDescription? description, Exception exception, EndpointChange change = EndpointChange.None)
    {
        var problem = EndpointErrors.Classify(exception);

        // Right after a device appears, opening it can fail for a moment; so a device that turns out to
        // be gone is tried again soon as well, and not only when Windows reports the next change.
        RetryAfter(BackoffFor(++_failures));
        var state = problem is EndpointProblem.NotFound or EndpointProblem.NotPresent ? EndpointState.Waiting : EndpointState.Failed;
        SetStatus(target, description, state, problem, exception, change);
    }

    private async Task CloseAsync()
    {
        if (_stream is not { } stream)
        {
            return;
        }

        _stream = null;
        _host.Retire(_role, stream);
        var closed = await DisposeAsync(stream).ConfigureAwait(false);
        _host.Closed(_role, stream, abandoned: !closed);
    }

    /// <returns>Whether it is known to have closed.</returns>
    private async Task<bool> DisposeAsync(IEndpointStream stream)
    {
        try
        {
            return await TimeLimit.RunAsync(stream.Dispose, CallLimit, _time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A device that disappeared can fail to close. There is nothing left to release, but nothing says
            // either that its thread has ended.
            return false;
        }
    }

    private void SetRunning(EndpointTarget target, EndpointDescription description, EndpointChange change = EndpointChange.None)
    {
        EndpointProblem problem;
        lock (_gate)
        {
            problem = RunningProblem(target);
        }

        SetStatus(target, description, EndpointState.Running, problem, change: change);
    }

    private void SetStatus(
        EndpointTarget target,
        EndpointDescription? description,
        EndpointState state,
        EndpointProblem problem,
        Exception? exception = null,
        EndpointChange change = EndpointChange.None)
    {
        EndpointStatus status;
        bool changed;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var retries = state is EndpointState.Waiting or EndpointState.Failed;
            status = new EndpointStatus
            {
                Role = _role,
                State = state,
                Problem = problem,
                HResult = exception?.HResult ?? 0,
                Detail = exception?.Message,
                DeviceId = target.Device.DeviceId,
                DeviceName = description?.Device.Name ?? target.Device.LastKnownName,
                DeviceSampleRate = description?.Device.SampleRate ?? 0,
                DeviceChannelCount = description?.Device.ChannelCount ?? 0,
                Generation = _generation,
                Since = _status.State == state && _status.Problem == problem ? _status.Since : now,
                NextRetryAt = retries ? ToTime(_dueAt) : null,
            };
            changed = status with { NextRetryAt = null } != _status with { NextRetryAt = null };
            _status = status;
        }

        if (changed || change != EndpointChange.None)
        {
            _host.OnStatusChanged(status, change);
        }
    }

    private void RetryAfter(TimeSpan delay)
    {
        lock (_gate)
        {
            // A change reported in the meantime sets its own, sooner time.
            _dueAt ??= Now() + delay.Ticks;
        }
    }

    private static TimeSpan BackoffFor(int failures) => Backoff[Math.Clamp(failures - 1, 0, Backoff.Length - 1)];

    private enum PairCheck
    {
        // Not looked at since the last change.
        Unchecked,

        // Separate devices: others may hear the microphone.
        Safe,

        // Parts of one device.
        Loop,

        // Windows could not say.
        Unknown,

        // Windows did not answer in time.
        NoAnswer,
    }
}
