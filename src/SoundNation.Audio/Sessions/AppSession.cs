using System.Runtime.InteropServices.Marshalling;
using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// One audio session of another program. On the mixer's thread, apart from what <see cref="Events"/> receives.
/// </summary>
internal sealed unsafe partial class AppSession : IAppSession
{
    // Goes with each of our changes and comes back in Windows' event, so that our own can be told from others. Another one in each run.
    private static readonly Guid Context = Guid.NewGuid();

    private readonly IAudioSessionControl2 _control;
    private readonly ISimpleAudioVolume _volume;
    private readonly IAudioMeterInformation _meter;
    private readonly Events _events;
    private volatile bool _isActive;

    // Why Windows disconnected a session: its device was unplugged or disabled, or the audio service has stopped.
    private const int DeviceRemoved = 0;
    private const int ServiceStopped = 1;

    /// <param name="control">The session. This object releases it.</param>
    /// <param name="device">The device it is on.</param>
    /// <param name="feedsMicrophone">Whether what is played there comes out of a microphone.</param>
    /// <param name="onEvent">Called on a thread of Windows.</param>
    public AppSession(IAudioSessionControl2 control, AudioDeviceInfo device, bool feedsMicrophone, Action<AppSession, SessionEvent, (float Volume, bool IsMuted)> onEvent)
    {
        _control = control;
        _volume = (ISimpleAudioVolume)control;
        _meter = (IAudioMeterInformation)control;
        DeviceId = device.Id;
        DeviceName = device.Name;
        FeedsMicrophone = feedsMicrophone;
        SessionInterop.Check(control.GetSessionIdentifier(out var id));
        SessionInterop.Check(control.GetSessionInstanceIdentifier(out var instanceId));
        Id = id;
        InstanceId = instanceId;
        _events = new(this, onEvent);
    }

    public string Id { get; }

    public string InstanceId { get; }

    public required string Key { get; init; }

    public required string Name { get; init; }

    public required string? ProgramPath { get; init; }

    public required string? ProgramFile { get; init; }

    public required uint? ProcessId { get; init; }

    public string DeviceId { get; }

    public string DeviceName { get; }

    public bool FeedsMicrophone { get; }

    public bool IsActive => _isActive;

    /// <summary>Gets a value indicating whether it was let go of.</summary>
    public bool IsReleased { get; private set; }

    /// <summary>
    /// Starts to report events.
    /// </summary>
    /// <returns>Whether the session goes on. One that has ended is of no use.</returns>
    public bool Watch()
    {
        // First the events, then the state, so that no change of it is missed.
        if (_control.RegisterAudioSessionNotification(_events) < 0 || _control.GetState(out var state) < 0)
        {
            return false;
        }

        _isActive = state == SessionInterop.StateActive;
        return state != SessionInterop.StateExpired;
    }

    public (float Volume, bool IsMuted)? Read() =>
        _volume.GetMasterVolume(out var volume) >= 0 && _volume.GetMute(out var isMuted) >= 0 ? (Math.Clamp(volume, 0, 1), isMuted != 0) : null;

    public bool SetVolume(float volume)
    {
        var context = Context;
        return _volume.SetMasterVolume(volume, &context) >= 0;
    }

    public bool SetMuted(bool isMuted)
    {
        var context = Context;
        return _volume.SetMute(isMuted ? 1 : 0, &context) >= 0;
    }

    public float ReadPeak() => _meter.GetPeakValue(out var peak) >= 0 ? peak : 0;

    public void Release()
    {
        IsReleased = true;

        // Windows goes on calling a client that never signed off. One call may still be on its way, which does no harm.
        _ = _control.UnregisterAudioSessionNotification(_events);
        SessionInterop.Release(_control);
    }

    /// <summary>
    /// What Windows calls. It only passes on that something happened, and never waits.
    /// </summary>
    [GeneratedComClass]
    internal sealed partial class Events(AppSession session, Action<AppSession, SessionEvent, (float Volume, bool IsMuted)> onEvent) : IAudioSessionEvents
    {
        public int OnDisplayNameChanged(char* name, Guid* context) => 0;

        public int OnIconPathChanged(char* path, Guid* context) => 0;

        public int OnSimpleVolumeChanged(float level, int isMuted, Guid* context)
        {
            // The value is only a hint: when two change it at the same moment, it can be the other one's.
            if (context is null || *context != Context)
            {
                onEvent(session, SessionEvent.Touched, (Math.Clamp(level, 0, 1), isMuted != 0));
            }

            return 0;
        }

        public int OnChannelVolumeChanged(uint channelCount, float* levels, uint changedChannel, Guid* context) => 0;

        public int OnGroupingParamChanged(Guid* grouping, Guid* context) => 0;

        public int OnStateChanged(int state)
        {
            session._isActive = state == SessionInterop.StateActive;
            onEvent(session, state == SessionInterop.StateExpired ? SessionEvent.Ended : SessionEvent.ActivityChanged, default);
            return 0;
        }

        public int OnSessionDisconnected(int reason)
        {
            onEvent(session, reason is DeviceRemoved or ServiceStopped ? SessionEvent.DeviceLost : SessionEvent.Ended, default);
            return 0;
        }
    }
}

/// <summary>What happened to a session.</summary>
internal enum SessionEvent
{
    /// <summary>Something else than SoundNation set its volume or mute.</summary>
    Touched,

    /// <summary>It began or stopped to play.</summary>
    ActivityChanged,

    /// <summary>Its last stream was closed, mostly because its program has ended.</summary>
    Ended,

    /// <summary>It has ended together with its device or with Windows' audio service.</summary>
    DeviceLost,
}
