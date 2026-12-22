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

    // Whether the wanted microphone and others output are known to be separate devices, as they are now.
    private bool _pairChecked;

    // Touched only by the loop.
    private IEndpointStream? _stream;
    private EndpointTarget? _streamTarget;
    private long _generation;
    private long _openedAt;
    private int _failures;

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
    public bool IsIdle => _signal.IsWaiting;

    /// <summary>Sets what the device should be.</summary>
    /// <param name="target">What is wanted.</param>
    /// <param name="retry">Whether to try again even if that is what was wanted before. A driver that hangs may cost a thread each time.</param>
    /// <returns>The status once the controller has acted on it: running, or not, and why.</returns>
    public Task<EndpointStatus> ApplyAsync(EndpointTarget target, bool retry = false)
    {
        var settled = new TaskCompletionSource<EndpointStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            var isNew = !target.AsksTheSameAs(_target);
            _pairChecked &= target.IsSamePairAs(_target);
            _target = target;
            if (!isNew && !retry)
            {
                return _lastRequest is { Task.IsCompleted: false } last ? last.Task : Task.FromResult(_status);
            }

            _lastRequest = settled;
            _waiting.Add(settled);
            _evaluateNow = true;
            _forgetFailures = true;
        }

        _signal.Set();
        return settled.Task;
    }

    /// <summary>Tries again now, whatever the state.</summary>
    public void Retry()
    {
        lock (_gate)
        {
            _evaluateNow = true;
            _forgetFailures = true;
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
            return _pairChecked && _target.IsPair(microphoneId, othersId);
        }
    }

    /// <summary>Takes a device change from Windows. Called on Windows' own thread, so it only makes a note.</summary>
    public void OnDeviceChanged(string deviceId)
    {
        lock (_gate)
        {
            // The others output matters to the microphone too, which must not belong to the same device.
            if (!string.Equals(deviceId, _target.Device.DeviceId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(deviceId, _target.OthersId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var now = Now();
            _firstChangeAt ??= now;
            _dueAt = Math.Min(now + Settle.Ticks, _firstChangeAt.Value + MaxSettle.Ticks);
            _forgetFailures = true;

            // It may have a new name.
            _pairChecked = false;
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

    private async Task RunAsync()
    {
        while (true)
        {
            EndpointTarget target;
            List<TaskCompletionSource<EndpointStatus>> settled = [];
            (long Generation, Exception? Exception)? stopped;
            bool evaluate;
            bool ending;
            lock (_gate)
            {
                target = _target;
                ending = _ending;
                stopped = _stopped;
                _stopped = null;
                evaluate = _evaluateNow || Now() >= _dueAt;
                if (evaluate)
                {
                    _evaluateNow = false;
                    _dueAt = null;
                    _firstChangeAt = null;
                    (settled, _waiting) = (_waiting, settled);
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

            if (evaluate)
            {
                await EvaluateAsync(target).ConfigureAwait(false);
                foreach (var waiter in settled)
                {
                    waiter.SetResult(Status);
                }
            }

            if (ending)
            {
                return;
            }

            TimeSpan? wait;
            lock (_gate)
            {
                wait = _dueAt is { } due ? TimeSpan.FromTicks(due - Now()) : null;
            }

            await _signal.WaitAsync(wait).ConfigureAwait(false);
        }
    }

    /// <summary>Compares what is wanted with what is there, and closes and opens as needed.</summary>
    private async Task EvaluateAsync(EndpointTarget target)
    {
        if (target.Device.DeviceId is null)
        {
            await CloseAsync().ConfigureAwait(false);
            SetStatus(target, null, EndpointState.Off, target.OffReason);
            return;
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

            return;
        }

        // An open microphone whose device does not answer stays only if it is already known to be safe. Left
        // open it would look as if it worked, while others hear nothing.
        SetPairChecked(target, problem);
        if (keep && (problem == EndpointProblem.None || (problem == EndpointProblem.Unresponsive && IsKnownSafe(target))))
        {
            // Nothing to change. If Windows took the stream away, the stream itself reports it.
            SetStatus(target, description ?? _stream!.Description, EndpointState.Running, EndpointProblem.None);
            return;
        }

        await CloseAsync().ConfigureAwait(false);
        switch (problem)
        {
            case EndpointProblem.None:
                await OpenAsync(target, description!).ConfigureAwait(false);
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
    }

    private void SetPairChecked(EndpointTarget target, EndpointProblem problem)
    {
        lock (_gate)
        {
            if (problem == EndpointProblem.Unresponsive
                || (problem == EndpointProblem.None && (_firstChangeAt is not null || !target.IsSamePairAs(_target))))
            {
                // No answer, or one that a change has overtaken; that change is looked at next.
                return;
            }

            _pairChecked = problem == EndpointProblem.None;
        }

        _host.OnFeedbackChecked();
    }

    private bool IsKnownSafe(EndpointTarget target)
    {
        lock (_gate)
        {
            return target.OthersId is null || _pairChecked;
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

        // Checked even while the others output is absent: its name is still known, and it may come back.
        if (target.OthersId is { } othersId
            && target.AllowedPair?.Is(deviceId, othersId) != true
            && _system.Describe(othersId) is { } others
            && description.IsSameDeviceAs(others))
        {
            return (description, EndpointProblem.FeedbackLoop);
        }

        return (description, description.IsActive ? EndpointProblem.None : EndpointProblem.NotPresent);
    }

    private async Task OpenAsync(EndpointTarget target, EndpointDescription description)
    {
        var generation = ++_generation;
        SetStatus(target, description, EndpointState.Opening, EndpointProblem.None);
        try
        {
            var (completed, stream) = await TimeLimit.RunAsync(
                () => _host.Open(_role, description, target, exception => OnStreamStopped(generation, exception)),
                CallLimit,
                _time,
                onLateResult: static late => late.Dispose()).ConfigureAwait(false);
            if (!completed)
            {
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
            SetStatus(target, description, EndpointState.Running, EndpointProblem.None, change: EndpointChange.Opened);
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

    /// <returns>Whether it closed in time.</returns>
    private async Task<bool> DisposeAsync(IEndpointStream stream)
    {
        try
        {
            return await TimeLimit.RunAsync(stream.Dispose, CallLimit, _time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A device that disappeared fails to close; there is nothing left to release.
            return true;
        }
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
                NextRetryAt = retries && _dueAt is { } due ? now + TimeSpan.FromTicks(due - Now()) : null,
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
}
