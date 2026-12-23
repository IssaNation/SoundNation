using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using SoundNation.Audio;
using SoundNation.Audio.Sessions;
using SoundNation.Core.Mixer;

namespace SoundNation.Lab;

/// <content>
/// The part of <c>mixer try</c> about the device of an app. Windows keeps that for the helper's file, so only the helper is ever sent elsewhere,
/// and only between two devices that nobody hears.
/// </content>
internal static partial class MixerCommand
{
    private const string FirstName = "Steam Streaming Speakers";

    // What is played here comes out of a microphone, which is why the app offers it to nobody. The helper plays silence.
    private const string SecondName = "Steam Streaming Microphone";

    private static string HelperKey => MixerHelper.FileName.ToLowerInvariant();

    // The app's rule, except for the one device that the helper needs.
    private static Func<AudioDeviceInfo, bool> FeedsMicrophoneExcept(string? id) =>
        device => KnownCables.FeedsMicrophone(device) && !string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase);

    private static string? FindPlayback(AudioDeviceCatalog catalog, string deviceName) =>
        catalog.Enumerate().FirstOrDefault(device => device.Direction == AudioDeviceDirection.Render && device.DeviceName == deviceName)?.Id;

    private static bool IsSame(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static bool IsNoted(string notes) => File.Exists(notes) && File.ReadAllText(notes).Contains(MixerHelper.FileName, StringComparison.OrdinalIgnoreCase);

    // What Windows has stored about every program but the helper, to see that none of it changes.
    private static string[] StoredForOthers()
    {
        using var store = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Multimedia\Audio\DefaultEndpoint");
        List<string> found = [];
        foreach (var name in store?.GetSubKeyNames() ?? [])
        {
            using var key = store!.OpenSubKey(name);
            if (key?.GetValue(null) is string program && !program.EndsWith(@"\" + MixerHelper.FileName, StringComparison.OrdinalIgnoreCase))
            {
                found.Add($"{program}: {string.Join(", ", key.GetValueNames().Order(StringComparer.Ordinal).Select(value => $"{value}={key.GetValue(value)}"))}");
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }

    // What the stand-in sees Windows through: it says when a note is on the disk as Windows is about to be told, and when Windows has taken a device.
    private sealed class ToldSessions(WindowsSessions sessions, string notes, TextWriter output) : ISessionSource, IAppDevices
    {
        public const string Noted = "noted";
        public const string Taken = "taken";

        public IAppDevices? Devices => sessions.Devices is null ? null : this;

        public void Start() => sessions.Start();

        public void Dispose() => sessions.Dispose();

        public string? ReadDevice(uint processId, string program, AppDeviceRole role) => sessions.Devices!.ReadDevice(processId, program, role);

        public bool SetDevice(uint processId, string program, AppDeviceRole role, string deviceId)
        {
            if (IsNoted(notes))
            {
                output.WriteLine(Noted);
            }

            var isTaken = sessions.Devices!.SetDevice(processId, program, role, deviceId) && IsSame(ReadDevice(processId, program, role), deviceId);
            if (isTaken)
            {
                output.WriteLine(Taken);
            }

            return isTaken;
        }

        public bool CanPlayOn(string deviceId) => sessions.Devices!.CanPlayOn(deviceId);

        public bool IsDefault(string deviceId) => sessions.Devices!.IsDefault(deviceId);

        public string? FindName(string deviceId) => sessions.Devices!.FindName(deviceId);
    }

    private sealed partial class Trial
    {
        private string? _first;
        private string? _second;

        private string Devices => Path.Combine(_folder, "mixer-devices.json");

        private async Task DevicesAsync()
        {
            (_first, _second) = (FindPlayback(_catalog, FirstName), FindPlayback(_catalog, SecondName));
            if (_first is null || _second is null)
            {
                output.WriteLine($"skip  the device of an app: that needs \"{FirstName}\" and \"{SecondName}\", which Steam installs.");
                return;
            }

            var others = StoredForOthers();
            _deviceId = _first;
            try
            {
                await ChooseAsync();
                await RestoreLaterAsync();
                await DeviceCrashesAsync();
                await UninstallDevicesAsync();
            }
            finally
            {
                // Windows is not to remember a device for the helper.
                StopMixer();
                using var app = Start();
                app.Open();
                await HaveAsync(app, null);
            }

            Check("no other program has another device now", others.SequenceEqual(StoredForOthers()));
        }

        private async Task ChooseAsync()
        {
            using var app = Start();
            app.Open();
            await HaveAsync(app, _first);
            StartMixer(new());
            await CheckAsync("the device that was chosen in Windows is seen", () => IsOn(_first));
            Check("and nothing is noted", !File.Exists(Devices));

            // This stream is on a device that the helper chose itself, and stays there.
            _mixer!.SetDevice(HelperKey, _second);
            await CheckAsync("another one can be chosen", () => IsOn(_second) && IsNoted());
            await CheckAsync("an app that chose its device itself is told from one that follows", () => _snapshot!.Apps[0].StillOn?.DeviceId is { } id && IsSame(id, _first));
            app.Close();
            app.Follow(_first!, _second!);
            await CheckAsync("a new stream plays there", () => PlaysOn(app, _second));
            _mixer.SetDevice(HelperKey, _first);
            await CheckAsync("a stream moves while it plays, and back", () => IsOn(_first) && PlaysOn(app, _first));
            Check("the note goes when the old device is chosen", !IsNoted());
            _mixer.SetDevice(HelperKey, _second);
            await CheckAsync("and forth", () => IsOn(_second) && PlaysOn(app, _second));
            StopMixer();
            await Task.Delay(500);
            Check("quitting changes nothing", PlaysOn(app, _second) && IsNoted());
            app.End();

            using (var again = Start())
            {
                again.Follow(_first!, _second!);
                await CheckAsync("a program that starts again plays there, also without SoundNation", () => PlaysOn(again, _second));
                StartMixer(new());
                await CheckAsync("what it had before is still known", () => _snapshot?.DeviceChanges is [{ IsRunning: true, Before.Id: { } id }] && IsSame(id, _first));
                using var second = Start();
                second.Follow(_first!, _second!);
                Check("it can be restored", await _mixer!.RestoreAsync(new()) && _snapshot!.DeviceChanges.IsEmpty && !IsNoted());
                await CheckAsync("and all processes of the program move", () => PlaysOn(again, _first) && PlaysOn(second, _first));

                // Somebody else, in Windows.
                _mixer.SetDevice(HelperKey, _second);
                await CheckAsync("it is chosen once more", () => IsOn(_second) && IsNoted());
                await HaveAsync(again, _first);
                await _mixer.LookAtDeviceAsync(null);
                Check("a change in Windows is seen", IsOn(_first) && _snapshot!.DeviceChanges.IsEmpty);
                await CheckAsync("and ends the note", () => !IsNoted());
                Check("so nothing is restored", await _mixer.RestoreAsync(new()) && IsOn(_first));
            }

            StopMixer();
        }

        private async Task RestoreLaterAsync()
        {
            StartMixer(new());
            using (var app = Start())
            {
                app.Follow(_first!, _second!);
                await SeenAsync();
                _mixer!.SetDevice(HelperKey, _second);
                await CheckAsync("it moves", () => PlaysOn(app, _second));
                app.End();
            }

            await CheckAsync("the program has ended", () => _snapshot!.DeviceChanges is [{ IsRunning: false }]);
            Check("without the program nothing can be restored", !await _mixer!.RestoreAsync(new()) && _snapshot!.DeviceChanges is [{ IsToPutBack: true }]);
            StopMixer();
            StartMixer(new());
            using (var app = Start())
            {
                app.Follow(_first!, _second!);
                await CheckAsync("but as soon as it is there, also after a restart of SoundNation", () => PlaysOn(app, _first) && _snapshot?.DeviceChanges is [] && !IsNoted());
            }

            StopMixer();
        }

        private async Task DeviceCrashesAsync()
        {
            var (noted, taken) = (0, 0);
            for (var i = 0; i < 12; i++)
            {
                using var app = Start();
                app.Follow(_first!, _second!);
                var said = (await KillStandInAsync(app, "choosing")).Split(Environment.NewLine);
                noted += said.Contains(ToldSessions.Noted) ? 1 : 0;
                taken += said.Contains(ToldSessions.Taken) ? 1 : 0;
                var left = PlaysOn(app, _first) ? "the old" : "the other";
                StartMixer(new());
                await SeenAsync();
                Check($"SoundNation killed while it changes the device ({left} one was left): it can be restored", await _mixer!.RestoreAsync(new()) && !IsNoted());
                await CheckAsync("and the app is where it was", () => IsOn(_first) && PlaysOn(app, _first));
                StopMixer();
            }

            // Without that, nothing above was tried.
            Check($"before it was killed, a note was on the disk in {noted} of 12 runs, and Windows had taken another device in {taken}", noted > 0 && taken > 0);

            // Killed when the note was on the disk, and Windows not told yet.
            using var last = Start();
            last.Follow(_first!, _second!);
            StartMixer(new());
            await SeenAsync();
            _mixer!.SetDevice(HelperKey, _second);
            await CheckAsync("it moves", () => PlaysOn(last, _second) && IsNoted());
            var note = await File.ReadAllBytesAsync(Devices);
            await _mixer.RestoreAsync(new());
            StopMixer();
            await File.WriteAllBytesAsync(Devices, note);
            StartMixer(new());
            await CheckAsync("a note without its change goes, and changes nothing", () => IsOn(_first) && !IsNoted());
            StopMixer();
        }

        private async Task UninstallDevicesAsync()
        {
            using var app = Start();
            app.Follow(_first!, _second!);
            StartMixer(new());
            await SeenAsync();
            _mixer!.SetDevice(HelperKey, _second);
            await CheckAsync("it moves", () => PlaysOn(app, _second) && IsNoted());
            StopMixer();
            var clock = Stopwatch.StartNew();
            var isDone = MixerRecovery.Run(Journal, Devices, Only(_started), TimeSpan.FromSeconds(5), output.WriteLine);
            Check($"uninstalling puts it back, in {clock.ElapsedMilliseconds} ms", isDone && !IsNoted());
            await CheckAsync("and the app moves", () => PlaysOn(app, _first));
        }

        // Has Windows give the helper a device as if its user had chosen it there: by a mixer whose notes nobody reads.
        private async Task HaveAsync(MixerHelperProcess app, string? deviceId)
        {
            var folder = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            MixerSnapshot? snapshot = null;
            using (var mixer = Create(new(), Path.Combine(folder, "volumes"), Path.Combine(folder, "devices")))
            {
                mixer.Changed += now => Volatile.Write(ref snapshot, now);
                mixer.Start();
                await CheckAsync(string.Create(CultureInfo.InvariantCulture, $"Windows gives the helper {app.Id} {(deviceId is null ? "its default" : "a device")}"), () =>
                {
                    if (Volatile.Read(ref snapshot) is not { Apps: [{ Device: { } device }] })
                    {
                        return false;
                    }

                    if (deviceId is null ? device.Kind == MixerDeviceKind.Default : IsSame(device.Id, deviceId))
                    {
                        return true;
                    }

                    mixer.SetDevice(HelperKey, deviceId);
                    return false;
                });
            }

            Directory.Delete(folder, recursive: true);
        }

        // What the mixer says that Windows has.
        private bool IsOn(string? deviceId) => _snapshot?.Apps is [{ Device: { Kind: MixerDeviceKind.Chosen, Id: { } id } }] && IsSame(id, deviceId);

        private bool IsNoted() => MixerCommand.IsNoted(Devices);

        // Where its sound really goes, without the mixer.
        private static bool PlaysOn(MixerHelperProcess app, string? deviceId)
        {
            using var enumerator = new MMDeviceEnumerator();
            return MixerHelper.FindDevices(enumerator, app.Id) is [var id] && IsSame(id, deviceId);
        }
    }
}
