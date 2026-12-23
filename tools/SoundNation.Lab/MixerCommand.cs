using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NAudio.CoreAudioApi;
using SoundNation.Audio;
using SoundNation.Audio.Sessions;
using SoundNation.Core.Mixer;

namespace SoundNation.Lab;

/// <summary>
/// <c>mixer list</c> and <c>mixer try</c>: the app's mixer without the app.
/// </summary>
/// <remarks>
/// <c>list</c> only reads. <c>try</c> writes, but only to processes that it has started itself: the filter it gives to the mixer knows
/// their IDs and the file name of the helper, and no session of another program ever gets past it.
/// </remarks>
internal static partial class MixerCommand
{
    private const float Own = 0.8f;

    // Windows stores a volume 5 seconds after its last change.
    private static readonly TimeSpan Remembered = TimeSpan.FromSeconds(6.5);
    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(1.2);

    public static async Task<int> RunAsync(string[] args, TextWriter output)
    {
        switch (args.FirstOrDefault()?.ToUpperInvariant())
        {
            case "LIST" when args.Length == 1:
                return List(output);
            case "TRY":
                using (var trial = new Trial(output))
                {
                    return await trial.RunAsync(LabArguments.Parse(args[1..], ["--device"], []).GetRequired("--device"));
                }

            // Started by 'try' only.
            case "HELPER" when args.Length == 2:
                return MixerHelper.Run(args[1..], output);
            case "STAND-IN" when args.Length >= 5:
                return StandIn(args[1..], output);
            default:
                throw new LabUsageException("mixer needs 'list' or 'try --device <playback device>'.");
        }
    }

    // The same as the app sees, without anything that could write.
    private static int List(TextWriter output)
    {
        using var catalog = new AudioDeviceCatalog();
        var reader = new Reader();
        using var sessions = new WindowsSessions(reader, catalog, WindowsSessions.CreateFilter(only: null, Environment.ProcessPath), output.WriteLine);
        sessions.Start();
        foreach (var device in reader.Sessions.GroupBy(session => (session.DeviceName, session.FeedsMicrophone)))
        {
            output.WriteLine($"{device.Key.DeviceName}{(device.Key.FeedsMicrophone ? " (feeds a microphone: never changed)" : "")}");
            foreach (var session in device.OrderBy(session => session.Name, StringComparer.OrdinalIgnoreCase))
            {
                var (volume, isMuted) = session.Read() ?? default;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  {session.Name} ({session.Key}): {AppSorting.Sort(session.Key, session.ProgramPath)?.ToString() ?? "not sorted"}, {volume:P0}{(isMuted ? ", muted" : "")}{(session.IsActive ? ", plays" : "")}"));
            }
        }

        output.WriteLine($"{reader.Sessions.Count} sessions.");
        reader.Sessions.ForEach(session => session.Release());
        return LabCommandLine.Success;
    }

    // Plays the part of SoundNation until it is killed: a mixer whose fader moves all the time or rests, or that sends the app from one device to
    // the other.
    private static int StandIn(string[] args, TextWriter output)
    {
        var processId = uint.Parse(args[2], CultureInfo.InvariantCulture);
        var devices = args[4..];
        using var catalog = new AudioDeviceCatalog();
        using var mixer = new MixerThread(
            args[0],
            args[1],
            sink =>
            {
                var sessions = new WindowsSessions(sink, catalog, Only([processId]), _ => { }) { FeedsMicrophone = FeedsMicrophoneExcept(devices.LastOrDefault()) };
                return devices.Length > 0 ? new ToldSessions(sessions, args[1], output) : sessions;
            },
            devices.Length > 0 ? new() : Wish(50, isMuted: true),
            _ => { });
        mixer.Changed += snapshot =>
        {
            if (devices.Length > 0 ? !snapshot.Apps.IsEmpty : !snapshot.Changes.IsEmpty)
            {
                output.WriteLine("changed");
            }
        };
        mixer.Start();

        // It must not outlive the Lab either. Then it puts everything back.
        using var isLeft = new ManualResetEventSlim();
        new Thread(() =>
        {
            Console.In.ReadToEnd();
            isLeft.Set();
        })
        { IsBackground = true }.Start();
        for (var i = 0; !isLeft.Wait(args[3] == "resting" ? Timeout.Infinite : 8); i++)
        {
            if (devices.Length > 0)
            {
                mixer.SetDevice(HelperKey, devices[(i + 1) % devices.Length]);
            }
            else
            {
                mixer.SetWish(Wish(10 + (i % 80), isMuted: true));
            }
        }

        return LabCommandLine.Success;
    }

    private static MixerWish Wish(int percent, bool isMuted = false) =>
        new() { Settings = new MixerSettings().With(MixerHelper.FileName.ToLowerInvariant(), app => app.With(new MixLevel(percent, isMuted))) };

    // The one thing that stands between a try and the programs of whoever uses this PC.
    private static Func<uint, string?, bool> Only(IReadOnlyCollection<uint> started) =>
        (processId, path) =>
        {
            lock (started)
            {
                return started.Contains(processId) && string.Equals(Path.GetFileName(path), MixerHelper.FileName, StringComparison.OrdinalIgnoreCase);
            }
        };

    private sealed class Reader : ISessionSink
    {
        public List<IAppSession> Sessions { get; } = [];

        public bool TryPost(Action action) => false;

        public void Appeared(IAppSession session) => Sessions.Add(session);

        public void Touched(IAppSession session, (float Volume, bool IsMuted) reported)
        {
        }

        public void ActivityChanged(IAppSession session)
        {
        }

        public void Ended(IAppSession session)
        {
        }

        public void SetAccess(bool hasAccess)
        {
        }
    }

    private sealed partial class Trial(TextWriter output) : IDisposable
    {
        private readonly HashSet<uint> _started = [];
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SoundNation.Lab mixer " + Guid.NewGuid().ToString("N"));
        private readonly AudioDeviceCatalog _catalog = new();
        private readonly string _program = Path.Combine(AppContext.BaseDirectory, MixerHelper.FileName);
        private string _deviceId = "";
        private MixerThread? _mixer;
        private volatile MixerSnapshot? _snapshot;
        private int _failures;

        public void Dispose()
        {
            StopMixer();
            _catalog.Dispose();
        }

        private string Journal => Path.Combine(_folder, "mixer-journal.json");

        public async Task<int> RunAsync(string deviceName)
        {
            using (var enumerator = new MMDeviceEnumerator())
            using (var device = LabDevices.Find(enumerator, deviceName, DataFlow.Render))
            {
                _deviceId = device.ID;
            }

            if (_catalog.Enumerate().FirstOrDefault(device => device.Id == _deviceId) is not { } info || KnownCables.FeedsMicrophone(info))
            {
                throw new LabUsageException("The mixer leaves this device alone, because it feeds a microphone. Choose another one.");
            }

            output.WriteLine($"Lab process ID: {Environment.ProcessId}. Only processes of {MixerHelper.FileName} that this run starts are changed.");
            Directory.CreateDirectory(_folder);
            File.Copy(Environment.ProcessPath!, _program, overwrite: true);
            try
            {
                await ForgetAsync(Own);
                await UntouchedAsync();
                await ChangesAsync();
                await EndAndStartAsync();
                await TwoProcessesAsync();
                await CrashesAsync();
                await UninstallAsync();
                await DevicesAsync();
            }
            finally
            {
                StopMixer();
                await ForgetAsync(1);
                Directory.Delete(_folder, recursive: true);
                File.Delete(_program);
            }

            output.WriteLine(_failures == 0 ? "mixer try: all passed" : $"mixer try: {_failures} failed");
            return _failures == 0 ? LabCommandLine.Success : AudioCommands.Failed;
        }

        private async Task UntouchedAsync()
        {
            using var app = Start();
            app.Open();
            StartMixer(new());
            await SeenAsync();
            await Task.Delay(500);
            Check("nothing is changed before a fader moves", app.Get() == (Own, false) && !File.Exists(Journal));
            StopMixer();
            Check("nor at the end", app.Get() == (Own, false) && !File.Exists(Journal));
        }

        private async Task ChangesAsync()
        {
            using var app = Start();
            app.Open();
            StartMixer(new());
            await SeenAsync();
            _mixer!.SetWish(Wish(50));
            await CheckAsync("a level is applied", () => app.Get() == (Own * 0.5f, false));
            Check("and is in the journal", File.ReadAllText(Journal).Contains(MixerHelper.FileName, StringComparison.Ordinal));
            _mixer.SetWish(Wish(50, isMuted: true));
            await CheckAsync("a mute is applied", () => app.Get() == (Own * 0.5f, true));
            _mixer.SetWish(Wish(50));
            await CheckAsync("and taken back", () => app.Get() == (Own * 0.5f, false));

            // Until then it would count as what the program sets itself when it starts.
            await Task.Delay(StartTime);
            app.Set(0.6f, isMuted: false);
            await CheckAsync("a change from outside is seen", () => _snapshot!.Apps[0].Sessions[0] is { IsOutside: true, Level.Percent: 60 });
            await Task.Delay(500);
            Check("and stays", app.Get() == (0.6f, false));
            _mixer.SetWish(Wish(25));
            await CheckAsync("the next move starts from it", () => IsNear(app.Get(), 0.15f, false));
            Check("it can be restored", await _mixer.RestoreAsync(new()) && app.Get() == (0.6f, false) && _snapshot!.Changes.IsEmpty);
            await Task.Delay(Remembered);
            Check("and the journal is empty then", IsJournalEmpty());

            // Many quick moves, and each time what Windows has right after the last one.
            var random = new Random(1);
            for (var i = 0; i < 200; i++)
            {
                _mixer.SetWish(Wish(random.Next(10, 100)));
                await Task.Delay(8);
            }

            _mixer.SetWish(Wish(40));
            await CheckAsync("quick moves end at the last one", () => IsNear(app.Get(), 0.24f, false));
            await Task.Delay(500);
            Check("and are not taken for changes from outside", _snapshot!.Apps[0].Sessions[0] is { IsOutside: false, Level.Percent: 24 });
            StopMixer();
            Check("quitting puts it back", app.Get() == (0.6f, false) && IsJournalEmpty());
            app.Set(Own, isMuted: false);
        }

        private async Task EndAndStartAsync()
        {
            foreach (var isKilled in new[] { false, true })
            {
                StartMixer(Wish(50, isMuted: true));
                using (var app = Start())
                {
                    app.Open();
                    await CheckAsync("a new session gets the saved level", () => app.Get() == (Own * 0.5f, true));
                    app.End(isKilled);
                }

                await Task.Delay(Remembered);
                await CheckAsync("the journal is empty after the app has ended", IsJournalEmpty);
                StopMixer();
                using var again = Start();
                Check($"{(isKilled ? "a killed" : "an ended")} app starts with its own level", again.Open() == (Own, false));
            }

            // Quitting right after the app has ended, when Windows has stored nothing yet.
            StartMixer(Wish(50, isMuted: true));
            using (var app = Start())
            {
                app.Open();
                await CheckAsync("a level is applied", () => app.Get() == (Own * 0.5f, true));
                app.End();
                StopMixer();
            }

            await Task.Delay(Remembered);
            using (var again = Start())
            {
                Check("also when SoundNation quits at the same time", again.Open() == (Own, false));
            }

            // The same with both starting again at once: the app gets the old value, and SoundNation knows it.
            StartMixer(Wish(50, isMuted: true));
            using (var app = Start())
            {
                app.Open();
                await CheckAsync("a level is applied", () => app.Get() == (Own * 0.5f, true));
                app.End();
                StopMixer();
            }

            StartMixer(new());
            using (var app = Start())
            {
                var first = app.Open();
                await CheckAsync(string.Create(CultureInfo.InvariantCulture, $"and when both start again at once (heard first at {first.Volume:0.##})"), () => app.Get() == (Own, false));
                await Task.Delay(Remembered);
                Check("the journal is empty then", IsJournalEmpty());
            }

            StopMixer();

            // A program that sets its own volume when it starts.
            StartMixer(Wish(50));
            using (var app = Start())
            {
                app.Open();
                app.Set(0.6f, isMuted: false);
                await CheckAsync("the level applies to what a program sets when it starts", () => IsNear(app.Get(), 0.3f, false));
                StopMixer();
                Check("and that goes back", app.Get() == (0.6f, false));
                app.Set(Own, isMuted: false);
            }

            await Task.Delay(Remembered);

            // A program that starts again at once can still get the old value.
            StartMixer(Wish(50));
            for (var i = 0; i < 3; i++)
            {
                using var app = Start();
                var clock = Stopwatch.StartNew();
                var first = app.Open();
                await CheckAsync(string.Create(CultureInfo.InvariantCulture, $"a quick restart gets the level (heard first at {first.Volume:0.##})"), () => app.Get() == (Own * 0.5f, false));
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      at the latest {clock.ElapsedMilliseconds} ms after it began to open its stream"));

                // The process goes on, only its stream ends.
                app.Close();
                await Task.Delay(200);
                app.Open();
                await CheckAsync("and with a new stream", () => app.Get() == (Own * 0.5f, false));
            }

            StopMixer();
            await Task.Delay(Remembered);
            using var last = Start();
            Check("and its own one after all", last.Open() == (Own, false));
        }

        private async Task TwoProcessesAsync()
        {
            StartMixer(Wish(50));
            using var first = Start();
            using var second = Start();
            first.Open();
            second.Open();
            await CheckAsync("two processes of one program get the level", () => first.Get() == (Own * 0.5f, false) && second.Get() == (Own * 0.5f, false));
            first.End();
            await Task.Delay(Remembered);
            Check("one goes on when the other ends", second.Get() == (Own * 0.5f, false) && !IsJournalEmpty());
            second.End();
            await Task.Delay(Remembered);
            Check("the journal is empty when both have ended", IsJournalEmpty());
            StopMixer();
            using var again = Start();
            Check("and it starts with its own level", again.Open() == (Own, false));
        }

        private async Task CrashesAsync()
        {
            // Killed at rest and in the middle of moving the fader, with the app still running, restarted, or restarted before Windows stored it.
            foreach (var (how, app, wait) in new[] { ("resting", "runs", 0), ("moving", "runs", 0), ("moving", "runs", 0), ("moving", "runs", 7), ("resting", "restarts", 0), ("moving", "restarts", 0), ("moving", "restarts", 7) })
            {
                var helper = Start();
                try
                {
                    helper.Open();
                    await KillStandInAsync(helper, how);
                    var left = helper.Get();
                    var name = string.Create(CultureInfo.InvariantCulture, $"SoundNation killed ({how}, {wait} s ago), app {app}");
                    Check($"{name}: it is left at {left.Volume:0.###}, muted", left.IsMuted && left.Volume < Own - 0.01f);
                    await Task.Delay(TimeSpan.FromSeconds(wait));
                    if (app == "restarts")
                    {
                        helper.End();
                        helper.Dispose();
                        helper = Start();
                        helper.Open();
                    }

                    StartMixer(new());
                    await CheckAsync($"{name}: the next start puts it back", () => helper.Get() == (Own, false));
                    await Task.Delay(Remembered);
                    Check($"{name}: and the journal is empty", IsJournalEmpty());
                    StopMixer();
                }
                finally
                {
                    helper.Dispose();
                }
            }
        }

        private async Task UninstallAsync()
        {
            using var app = Start();
            app.Open();
            await KillStandInAsync(app, "resting");
            var clock = Stopwatch.StartNew();
            var isDone = MixerRecovery.Run(Journal, Devices, Only(_started), TimeSpan.FromSeconds(5), output.WriteLine);
            Check($"uninstalling after a crash puts it back, in {clock.ElapsedMilliseconds} ms", isDone && app.Get() == (Own, false) && IsJournalEmpty());
        }

        // Has the helper set its own volume, and waits until Windows remembers that and nothing else.
        private async Task ForgetAsync(float volume)
        {
            using var app = Start();
            app.Open();
            app.Set(volume, isMuted: false);
            await Task.Delay(Remembered);
        }

        private MixerHelperProcess Start() => new(_program, _deviceId, id =>
        {
            lock (_started)
            {
                _started.Add(id);
            }
        });

        // Lets a second Lab be SoundNation for a moment, and kills it. Returns what it said until then.
        private async Task<string> KillStandInAsync(MixerHelperProcess app, string how)
        {
            string[] devices = how == "choosing" ? [_first!, _second!] : [];
            using var mixer = Process.Start(new ProcessStartInfo(
                Environment.ProcessPath!, ["mixer", "stand-in", Journal, Devices, app.Id.ToString(CultureInfo.InvariantCulture), how, .. devices])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            await mixer.StandardOutput.ReadLineAsync();

            // Read all the time: it would stand still once nobody takes what it says.
            var said = mixer.StandardOutput.ReadToEndAsync();
            await Task.Delay(Random.Shared.Next(300, 900));
            mixer.Kill();
            await mixer.WaitForExitAsync();
            return await said;
        }

        private MixerThread Create(MixerWish wish, string journal, string devices) => new(
            journal,
            devices,
            sink => new WindowsSessions(sink, _catalog, Only(_started), output.WriteLine) { FeedsMicrophone = FeedsMicrophoneExcept(_second) },
            wish,
            output.WriteLine);

        private void StartMixer(MixerWish wish)
        {
            _snapshot = null;
            _mixer = Create(wish, Journal, Devices);
            _mixer.Changed += snapshot => _snapshot = snapshot;
            _mixer.Start();
        }

        private void StopMixer()
        {
            if (_mixer?.Stop(TimeSpan.FromSeconds(5)) == false)
            {
                Check("the mixer ends", false);
            }

            _mixer = null;
        }

        private Task SeenAsync() => CheckAsync("the app is seen", () => _snapshot?.Apps.Length == 1);

        // Apart from what a quit put back a moment ago.
        private bool IsJournalEmpty()
        {
            if (!File.Exists(Journal))
            {
                return true;
            }

            using var journal = JsonDocument.Parse(File.ReadAllText(Journal));
            return journal.RootElement.GetProperty("entries").EnumerateArray().All(entry => IsBack(entry, "volume") && IsBack(entry, "mute"));

            static bool IsBack(JsonElement entry, string name) =>
                !entry.TryGetProperty(name, out var note) || note.ValueKind == JsonValueKind.Null || (note.TryGetProperty("putBack", out var time) && time.ValueKind != JsonValueKind.Null);
        }

        private static bool IsNear((float Volume, bool IsMuted) now, float volume, bool isMuted) => Math.Abs(now.Volume - volume) < 1e-4 && now.IsMuted == isMuted;

        private async Task CheckAsync(string what, Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            var isSo = condition();
            while (!isSo && clock.Elapsed < TimeSpan.FromSeconds(3))
            {
                await Task.Delay(5);
                isSo = condition();
            }

            Check(what, isSo);
        }

        private void Check(string what, bool isSo)
        {
            output.WriteLine($"{(isSo ? "pass" : "FAIL")}  {what}");
            _failures += isSo ? 0 : 1;
        }
    }
}
