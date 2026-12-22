using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// Finds the audio sessions of other programs on all playback devices, and reaches the device that each program has. It opens no stream and changes
/// nothing itself.
/// </summary>
/// <remarks>
/// It is made, used and disposed on the mixer's thread, which owns all COM objects. The callbacks of Windows only post to it.
/// </remarks>
public sealed partial class WindowsSessions : ISessionSource
{
    /// <summary>
    /// The name of the environment variable that limits the mixer to some programs, for tries on a PC that is in use: file names, separated by semicolons.
    /// </summary>
    public const string OnlyVariable = "SOUNDNATION_MIXER_ONLY";

    // AUDCLNT_E_SERVICE_NOT_RUNNING
    private const int ServiceNotRunning = unchecked((int)0x88890010);

    // Plugging in a device causes a burst of changes.
    private static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(300);

    private readonly ISessionSink _sink;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly Func<uint, string?, bool> _accepts;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Device> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _names = [];
    private readonly WindowsAppDevices? _appDevices;
    private readonly Timer _refresh;
    private int _failure;
    private bool _isDisposed;

    /// <param name="sink">Where to report to.</param>
    /// <param name="catalog">The PC's devices.</param>
    /// <param name="accepts">Tells by its ID and path, if known, whether a process may be seen and changed.</param>
    /// <param name="log">Records an event.</param>
    public WindowsSessions(ISessionSink sink, IAudioDeviceCatalog catalog, Func<uint, string?, bool> accepts, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(accepts);
        ArgumentNullException.ThrowIfNull(log);

        _sink = sink;
        _catalog = catalog;
        _accepts = accepts;
        _log = log;
        _appDevices = WindowsAppDevices.TryCreate(catalog, device => !FeedsMicrophone(device), accepts);
        if (_appDevices is null)
        {
            log("The device of single apps cannot be chosen: this Windows does not have what that needs.");
        }

        _refresh = new(_ => sink.TryPost(Refresh));
    }

    /// <inheritdoc/>
    public IAppDevices? Devices => _appDevices;

    /// <summary>
    /// Gets what tells whether something played on a device comes out of a microphone, and so is not to be changed. Only for the Lab, whose helper
    /// plays silence there.
    /// </summary>
    public Func<AudioDeviceInfo, bool> FeedsMicrophone { get; init; } = KnownCables.FeedsMicrophone;

    /// <summary>Gets the time until it is tried again to list or open the devices after that did not work.</summary>
    internal TimeSpan RetryTime { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Tells which processes the app may see and change: all but its own program, or only those that an environment variable names.
    /// </summary>
    /// <param name="only">The value of <see cref="OnlyVariable"/>.</param>
    /// <param name="ownPath">The path of the running program.</param>
    public static Func<uint, string?, bool> CreateFilter(string? only, string? ownPath)
    {
        if (string.IsNullOrWhiteSpace(only))
        {
            // By its path, which also leaves out the processes that it starts of itself.
            return (_, path) => path is null || !string.Equals(path, ownPath, StringComparison.OrdinalIgnoreCase);
        }

        var names = only.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (_, path) => path is not null && names.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public void Start()
    {
        _catalog.DevicesChanged += OnDevicesChanged;
        Refresh();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _isDisposed = true;
        _catalog.DevicesChanged -= OnDevicesChanged;
        _refresh.Dispose();
        foreach (var device in _devices.Values)
        {
            device.Close();
        }

        _devices.Clear();
        _appDevices?.Dispose();
    }

    private void OnDevicesChanged(object? sender, EventArgs e) => RefreshIn(QuietTime);

    private void RefreshIn(TimeSpan delay)
    {
        try
        {
            _refresh.Change(delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // An event that was on its way.
        }
    }

    // Opens the devices that are new, and lets go of those that are gone or have to be opened again.
    private void Refresh()
    {
        if (_isDisposed)
        {
            return;
        }

        // While the audio service is not there, nobody tells when it is back.
        var devices = _catalog.TryEnumerate();
        var present = (devices ?? []).Where(device => device.Direction == AudioDeviceDirection.Render).ToDictionary(device => device.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, device) in _devices.Where(device => device.Value.IsStale || !present.ContainsKey(device.Key)).ToList())
        {
            _devices.Remove(id);
            foreach (var session in device.Sessions.Values)
            {
                _sink.Ended(session);
            }

            device.Close();
        }

        var failure = devices is null ? ServiceNotRunning : 0;
        foreach (var (id, info) in present.Where(device => !_devices.ContainsKey(device.Key)))
        {
            Device? device = null;
            try
            {
                device = new(info, this);
                device.Open();
                _devices.Add(id, device);
            }
            catch (SessionException exception)
            {
                device?.Close();
                failure = exception.HResult;
            }
        }

        if (failure != 0)
        {
            RefreshIn(RetryTime);
            if (failure != _failure)
            {
                _log($"The mixer could not open a device: 0x{failure:X8}.");
            }
        }

        _failure = failure;
        _appDevices?.ForgetNames();

        _sink.SetAccess(failure == 0 || _devices.Count > 0);
    }

    // Takes over the reference. Called on the mixer's thread with sessions that were there and new ones, which can be the same.
    private void Add(Device device, nint pointer)
    {
        var control = SessionInterop.Wrap<IAudioSessionControl2>(pointer);
        var isKept = false;
        AppSession? session = null;
        try
        {
            if (_isDisposed || device.IsClosed || Identify(control) is not { } app)
            {
                return;
            }

            session = new(control, device.Info, FeedsMicrophone(device.Info), OnEvent)
            {
                Key = app.Key,
                Name = app.Name,
                ProgramPath = app.Path,
                ProgramFile = app.File,
                ProcessId = app.ProcessId,
            };
            if (device.Sessions.GetValueOrDefault(session.InstanceId) is null or { IsReleased: true } && session.Watch())
            {
                isKept = true;
                device.Sessions[session.InstanceId] = session;
                _sink.Appeared(session);
            }
        }
        catch (SessionException)
        {
            // It has ended in this moment.
        }
        finally
        {
            if (!isKept)
            {
                if (session is not null)
                {
                    session.Release();
                }
                else
                {
                    SessionInterop.Release(control);
                }
            }
        }

        // On a thread of Windows.
        void OnEvent(AppSession from, SessionEvent what, (float Volume, bool IsMuted) reported) => _sink.TryPost(() => Handle(device, from, what, reported));
    }

    private void Handle(Device device, AppSession session, SessionEvent what, (float Volume, bool IsMuted) reported)
    {
        var isKnown = device.Sessions.GetValueOrDefault(session.InstanceId) == session && !session.IsReleased;
        switch (what)
        {
            case SessionEvent.Touched when isKnown:
                _sink.Touched(session, reported);
                break;
            case SessionEvent.ActivityChanged when isKnown:
                _sink.ActivityChanged(session);
                break;
            case SessionEvent.ActivityChanged when !device.IsClosed && !session.IsReleased && device.Sessions.TryAdd(session.InstanceId, session):
                // A program that runs on has opened a stream again, before the session was let go of.
                _sink.Appeared(session);
                break;
            case SessionEvent.Ended or SessionEvent.DeviceLost when isKnown:
                device.Sessions.Remove(session.InstanceId);
                _sink.Ended(session);
                break;
        }

        if (what == SessionEvent.DeviceLost && !device.IsStale)
        {
            // It may be there again before anybody looks, but what lists its sessions does not work any more.
            device.IsStale = true;
            RefreshIn(QuietTime);
        }
    }

    private (string Key, string Name, string? Path, string? File, uint? ProcessId)? Identify(IAudioSessionControl2 control)
    {
        // For sessions of several processes it gives the first one, with a code that is no error.
        var result = control.GetProcessId(out var processId);
        SessionInterop.Check(result);
        var isSystemSounds = control.IsSystemSoundsSession() == 0;
        var program = isSystemSounds || processId == 0 ? null : SessionInterop.FindProgram(processId);
        if (!_accepts(processId, program))
        {
            return null;
        }

        if (isSystemSounds)
        {
            return (MixerApp.SystemSoundsKey, Texts.MixerEngine_SystemSounds, null, null, null);
        }

        if (program is null)
        {
            // Protected, or gone. The identifier has the path too, as the system names it: {device}|\Device\HarddiskVolume3\...\program.exe%b{session}
            SessionInterop.Check(control.GetSessionIdentifier(out var id));
            var path = id[(id.IndexOf('|') + 1)..];
            var end = path.LastIndexOf("%b", StringComparison.Ordinal);
            var fileName = Path.GetFileName(end < 0 ? path : path[..end]);
            return fileName.Length == 0 ? null : (fileName.ToLowerInvariant(), Path.GetFileNameWithoutExtension(fileName), null, null, null);
        }

        var (key, main) = AppSorting.Identify(program, File.Exists);
        return (key, NameOf(main), main, program, result == SessionInterop.NoSingleProcess ? null : processId);
    }

    private string NameOf(string path)
    {
        if (!_names.TryGetValue(path, out var name))
        {
            try
            {
                name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            _names[path] = name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(path) : name;
        }

        return name;
    }

    /// <summary>A playback device whose sessions are watched.</summary>
    private sealed class Device(AudioDeviceInfo info, WindowsSessions owner)
    {
        private IAudioSessionManager2? _manager;
        private Notification? _notification;

        public AudioDeviceInfo Info => info;

        /// <summary>Gets the sessions that go on, by their instance ID.</summary>
        public Dictionary<string, AppSession> Sessions { get; } = [];

        /// <summary>Gets a value indicating whether it is not watched any more.</summary>
        public bool IsClosed { get; private set; }

        /// <summary>Gets or sets a value indicating whether it has to be opened again.</summary>
        public bool IsStale { get; set; }

        public void Open()
        {
            _manager = SessionInterop.GetSessionManager(info.Id);

            // First the notification, then the list, which also makes the notification work. A session that comes in between is in both.
            var notification = new Notification(control => owner._sink.TryPost(() => owner.Add(this, control)));
            SessionInterop.Check(_manager.RegisterSessionNotification(notification));
            _notification = notification;
            SessionInterop.Check(_manager.GetSessionEnumerator(out var pointer));
            var sessions = SessionInterop.Wrap<IAudioSessionEnumerator>(pointer);
            try
            {
                SessionInterop.Check(sessions.GetCount(out var count));
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var control) >= 0)
                    {
                        owner.Add(this, control);
                    }
                }
            }
            finally
            {
                SessionInterop.Release(sessions);
            }
        }

        public void Close()
        {
            IsClosed = true;
            if (_manager is null)
            {
                return;
            }

            if (_notification is not null)
            {
                _ = _manager.UnregisterSessionNotification(_notification);
            }

            SessionInterop.Release(_manager);
            _manager = null;
        }
    }

    /// <summary>What Windows calls for a new session.</summary>
    [GeneratedComClass]
    internal sealed partial class Notification(Func<nint, bool> onCreated) : IAudioSessionNotification
    {
        public int OnSessionCreated(nint control)
        {
            // For the mixer's thread, which gives it back. If that has ended, nobody else does.
            Marshal.AddRef(control);
            if (!onCreated(control))
            {
                Marshal.Release(control);
            }

            return 0;
        }
    }
}
