using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.App.Startup;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core.Backups;
using SoundNation.Core.Library;
using SoundNation.Core.Paths;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Tests.Updates;
using SoundNation.Core.Updates;

namespace SoundNation.App.Tests;

/// <summary>
/// The whole app without devices: the real services and view models on a fake engine, and a real library in a
/// temporary folder. For tests with <c>[AvaloniaFact]</c> or <c>[AvaloniaTheory]</c>, which run on the UI thread.
/// </summary>
internal sealed class TestApp : IDisposable
{
    public static readonly AudioDeviceInfo Headphones =
        new("{0.0.0.00000000}.{headphones}", "Headphones", AudioDeviceDirection.Render, 48000, 2) { IsDefault = true };

    public static readonly AudioDeviceInfo Cable =
        new("{0.0.0.00000000}.{cable}", "CABLE Input", AudioDeviceDirection.Render, 48000, 2);

    public static readonly AudioDeviceInfo Microphone =
        new("{0.0.1.00000000}.{microphone}", "Desk Microphone", AudioDeviceDirection.Capture, 48000, 1) { IsDefault = true };

    private readonly TemporaryDirectory _directory = new();
    private readonly AppLog _log;
    private readonly CancellationTokenSource _stopUpdating = new();
    private readonly Task _updating = Task.CompletedTask;
    private bool _hasQuit;

    /// <param name="settings">The settings on disk; <see cref="SetUp"/> unless given.</param>
    /// <param name="store">The store, for one that fails or waits. It has its own settings.</param>
    /// <param name="loadProblem">Whether the settings could not be read.</param>
    /// <param name="directory">The data folder of an earlier run, to start again.</param>
    /// <param name="updates">Finds the updates; without it, the app is a copy that does not update itself.</param>
    /// <param name="isElevated">Whether the app says that it runs as administrator.</param>
    /// <param name="programFolder">Where the installed program is.</param>
    /// <param name="backupReport">What became of a backup that this start was to restore.</param>
    /// <param name="decoders">What reads files; this process unless given, which is much faster.</param>
    /// <param name="programs">The programs that run already.</param>
    public TestApp(
        AppSettings? settings = null,
        InMemorySettingsStore? store = null,
        SettingsLoadProblem loadProblem = SettingsLoadProblem.None,
        string? directory = null,
        FakeUpdateService? updates = null,
        bool isElevated = false,
        string programFolder = @"C:\Programs\SoundNation\current",
        BackupStartReport? backupReport = null,
        MediaDecoders? decoders = null,
        FakePrograms? programs = null)
    {
        Store = store ?? new(settings ?? SetUp);
        Directory = directory ?? _directory.Path;
        Settings = new(Store, loadProblem == SettingsLoadProblem.None ? Store.Stored : new(), loadProblem);
        var paths = PathsIn(Directory);
        if (updates is not null)
        {
            Updates = new(updates, () => Settings.Current.Updates, Store, TimeProvider.System, new RecordingUpdateLog());
            Settings.Changed += (_, _) => Updates.Refresh();
            _updating = Updates.RunAsync(_stopUpdating.Token);
        }

        Current = this;
        Programs = programs ?? new();
        Fetching = new(Changer);
        WindowsOutput = new(Catalog);
        _log = new(paths.LogsDirectory, TimeProvider.System);
        Services = new(TestViewModels.Info, paths, Settings, Engine, Catalog, Dialogs, Hotkeys, decoders ?? MediaDecoders.InThisProcess(), Programs, _log)
        {
            Updates = Updates,
            StartWithWindows = WindowsStartup.Create(TestViewModels.Info, AppLayout.Installed, programFolder, Registry),
            IsElevated = isElevated,
            BackupReport = backupReport ?? new(),
            Mixer = Mixer,
            WindowsOutput = WindowsOutput,
            VoiceChanging = Changer,
            EngineFetching = Fetching,
            FindPrograms = () => FindPrograms(),
        };
    }

    /// <summary>Gets the mixer.</summary>
    public FakeMixer Mixer { get; } = new();

    /// <summary>Gets the voice changer. It has no engine at first.</summary>
    public FakeVoiceChanging Changer { get; } = new();

    /// <summary>Gets what fetches the voice changer's engine. Nothing was begun at first.</summary>
    public FakeEngineFetching Fetching { get; }

    /// <summary>Gets or sets what finds the programs with a window. It runs in the background, as in the app.</summary>
    public Func<IReadOnlyList<RunningProgram>> FindPrograms { get; set; } = () => [];

    /// <summary>
    /// Gets the settings of a user who has done the setup: all devices chosen, the microphone on and not muted.
    /// </summary>
    public static AppSettings SetUp { get; } = new()
    {
        Setup = new() { Completed = true },
        Audio = new()
        {
            Me = Choose(Headphones),
            Others = Choose(Cable),
            Microphone = Choose(Microphone),
            VoiceSource = VoiceSourceChoice.Microphone,
            Channels = new() { Microphone = new() { Muted = false } },
        },
    };

    /// <summary>Gets the app of the test that runs, or of the last one.</summary>
    public static TestApp? Current { get; private set; }

    /// <summary>Gets names that the app shows and neither a sound, a board nor a device has now.</summary>
    public List<string> Names { get; } = [];

    /// <summary>Gets all that the app shows without having made it up: what the user and Windows call things.</summary>
    public IEnumerable<string> AllNames =>
    [
        .. Services.Session.Snapshot.Sounds.SelectMany(sound => (IEnumerable<string?>)[sound.Name, sound.Media?.OriginalFileName]).OfType<string>(),
        .. Services.Session.Snapshot.Boards.Select(board => board.Name),
        .. Names,
        .. Mixer.State.Apps.SelectMany(app => app.Sessions.Select(session => session.DeviceName).Append(app.Name)),
        .. Mixer.State.Changes.SelectMany(change => new[] { change.AppName, change.DeviceName }),
        .. Mixer.State.Apps.Select(app => app.Device?.Name).OfType<string>(),
        .. Mixer.State.DeviceChanges.SelectMany(change => new[] { change.AppName, change.Now.Name, change.Before.Name }).OfType<string>(),
        .. Changer.Voices.Select(voice => voice.Name),
        .. Catalog.Devices.Select(device => device.Name),
        .. Settings.Current.Outputs.Order.Select(device => device.Name).OfType<string>(),
        .. Settings.Current.Devices.Values.Select(device => device.Name).OfType<string>(),
        .. Settings.Current.Audio.Voice.Presets.Select(preset => preset.Name).OfType<string>(),
        .. Settings.Current.Profiles.Items.SelectMany(profile => profile.Programs.Append(profile.Name).Append(profile.PlayOn?.Name)).OfType<string>(),
    ];

    public string Directory { get; }

    public InMemorySettingsStore Store { get; }

    public SettingsService Settings { get; }

    public FakeAudioEngine Engine { get; } = new();

    public FakeAudioDeviceCatalog Catalog { get; } = new(Headphones, Cable, Microphone);

    /// <summary>Gets the programs that run.</summary>
    public FakePrograms Programs { get; }

    /// <summary>Gets what Windows plays to.</summary>
    public FakeWindowsOutput WindowsOutput { get; }

    public FakeDialogs Dialogs { get; } = new();

    public FakeGlobalHotkeys Hotkeys { get; } = new();

    /// <summary>Gets what looks for updates. It runs from the start, as in the app.</summary>
    public UpdateCoordinator? Updates { get; }

    public FakeStartupRegistry Registry { get; } = new();

    public AppServices Services { get; }

    /// <summary>Gets the length of the sounds that <see cref="AddSoundsAsync"/> makes. A long one takes a while to load.</summary>
    public TimeSpan SoundLength { get; init; } = TimeSpan.FromSeconds(0.25);

    /// <summary>Gets how loud those sounds are, from 0 to 1, at each place from 0 to 1 in them.</summary>
    public Func<double, double> SoundShape { get; init; } = _ => 0.06;

    /// <summary>Gets the lines of the log.</summary>
    public IReadOnlyList<string> LogLines => _log.ReadLastLines(int.MaxValue);

    public static AudioDeviceChoice Choose(AudioDeviceInfo device) => new() { DeviceId = device.Id, Name = device.Name };

    /// <summary>
    /// Runs the UI thread's work until something is so.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 20_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "It did not happen in time.");
            await Task.Delay(5);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// Starts the services and waits until the library is open.
    /// </summary>
    public async Task StartAsync()
    {
        Services.Start();
        await WaitUntilAsync(() => Services.Session.State != SessionState.Opening);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Adds short sounds, which are then in the library and, soon after, in memory.
    /// </summary>
    /// <param name="names">Their names.</param>
    /// <returns>Their IDs, in the same order.</returns>
    public async Task<SoundId[]> AddSoundsAsync(params string[] names)
    {
        Names.AddRange(names.SelectMany(name => new[] { name, name + ".wav" }));
        var folder = Path.Combine(_directory.Path, "files " + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        var files = names.Select((name, index) =>
        {
            var file = Path.Combine(folder, name + ".wav");
            File.WriteAllBytes(file, CreateWave(SoundLength, SoundShape, seed: name.GetHashCode(StringComparison.Ordinal) + index));
            return file;
        }).ToList();
        var report = await Services.Session.ImportAsync(files);
        Assert.Equal(names.Length, report.Results.Count);
        Dispatcher.UIThread.RunJobs();
        var ids = names.Select(name => Services.Session.Snapshot.Sounds.Single(sound => sound.Name == name).Id).ToArray();
        await Services.Session.Cache!.PreloadAsync(ids);
        return ids;
    }

    /// <summary>
    /// Turns a profile on as its game does, so not as what the user chose.
    /// </summary>
    public void StartGame(string profile)
    {
        _ = Settings.UpdateAsync(settings => ProfileSwitch.To(settings, profile));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Shows the main window.
    /// </summary>
    public MainWindow ShowWindow(ThemeVariant? theme = null)
    {
        var window = new MainWindow { DataContext = new MainWindowViewModel(Services) };
        if (theme is not null)
        {
            window.RequestedThemeVariant = theme;
        }

        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>
    /// Checks what a window shows, with <see cref="ScreenCheck"/>, and draws it.
    /// </summary>
    /// <returns>The picture. Its <c>Save</c> writes a PNG.</returns>
    public static Bitmap Capture(Window window)
    {
        ScreenCheck.Check(window);
        return Draw(window);
    }

    /// <summary>
    /// Draws a window.
    /// </summary>
    public static Bitmap Draw(Window window)
    {
        // For a picture that is kept, long enough for what glides into place, such as the mark beside the selected page.
        var isKept = Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 };
        for (var i = 0; i < (isKept ? 50 : 2); i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(isKept ? 10 : 0);
        }

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        return frame;
    }

    /// <summary>
    /// Quits as the app does.
    /// </summary>
    public void Quit(TimeSpan? limit = null)
    {
        _hasQuit = true;
        Services.Quit(limit ?? TimeSpan.FromSeconds(5));
    }

    public void Dispose()
    {
        if (!_hasQuit)
        {
            Engine.HoldStart?.TrySetResult();
            Engine.HoldConfigure?.TrySetResult();
            Engine.HoldDispose?.TrySetResult();
            Store.HoldSaves?.TrySetResult();
            Quit();
        }

        _stopUpdating.Cancel();
        Task.WhenAny(_updating).Wait(TimeSpan.FromSeconds(5));
        _stopUpdating.Dispose();
        _log.Dispose();
        _directory.Dispose();
    }

    internal static AppPaths PathsIn(string directory) => new(
        Path.Combine(directory, "program"),
        Path.Combine(directory, "roaming"),
        Path.Combine(directory, "local"),
        "SoundNation",
        _ => false);

    // Noise, different for each seed: the library keeps equal files once.
    private static byte[] CreateWave(TimeSpan length, Func<double, double> shape, int seed)
    {
        const int SampleRate = 48000;
        var random = new Random(seed);
        var samples = new byte[(int)(length.TotalSeconds * SampleRate) * 2];
        for (var i = 0; i < samples.Length; i += 2)
        {
            BitConverter.TryWriteBytes(samples.AsSpan(i), (short)(((random.NextDouble() * 2) - 1) * shape((double)i / samples.Length) * short.MaxValue));
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + samples.Length);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(samples.Length);
            writer.Write(samples);
        }

        return stream.ToArray();
    }
}
