using SoundNation.App.Diagnostics;
using SoundNation.App.Editor;
using SoundNation.App.Hotkeys;
using SoundNation.App.Settings;
using SoundNation.App.ViewModels;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core;
using SoundNation.Core.Backups;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Outputs;
using SoundNation.Core.Paths;
using SoundNation.Core.Profiles;
using SoundNation.Core.Updates;
using SoundNation.Platform.Windows.Input;
using SoundNation.Platform.Windows.Startup;

namespace SoundNation.App.Services;

/// <summary>
/// Everything the pages work with, made once by the composition root. Each page's view model gets this one
/// object, so a page that needs one service more changes nothing but itself.
/// </summary>
/// <remarks>On the UI thread only.</remarks>
internal sealed class AppServices
{
    private static readonly Uri MicrophonePrivacy = new("ms-settings:privacy-microphone");

    private readonly MicrophoneGuard _guard;
    private readonly IGlobalHotkeys _hotkeys;
    private readonly MediaDecoders _decoders;
    private FetchState _fetchState;

    /// <param name="info">The name and version of the app.</param>
    /// <param name="paths">The data folders.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="engine">The audio engine, not started. <see cref="Quit"/> disposes it.</param>
    /// <param name="catalog">The PC's devices.</param>
    /// <param name="dialogs">Shows dialogs.</param>
    /// <param name="hotkeys">The keyboard and mouse hotkeys, not started.</param>
    /// <param name="decoders">What reads sound files and pictures. <see cref="Quit"/> disposes it.</param>
    /// <param name="programs">Finds the games that have a profile.</param>
    /// <param name="log">The log of the app.</param>
    public AppServices(
        AppInfo info,
        IAppPaths paths,
        SettingsService settings,
        IAudioEngine engine,
        IAudioDeviceCatalog catalog,
        IDialogs dialogs,
        IGlobalHotkeys hotkeys,
        MediaDecoders decoders,
        IProgramWatcher programs,
        AppLog log)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(decoders);
        ArgumentNullException.ThrowIfNull(log);

        Info = info;
        Paths = paths;
        Settings = settings;
        Engine = engine;
        Dialogs = dialogs;
        _hotkeys = hotkeys;
        _decoders = decoders;
        Log = log;

        // Before anything can open a device. It may mute the microphone in the settings.
        _guard = new(settings, [paths.SettingsDirectory, paths.LibraryDirectory], log.Write);
        StartNote = _guard.ApplyAtStart();

        // And before anything uses a volume, an effect or a microphone of a game that has ended since.
        var (game, note) = ProfileControl.ApplyAtStart(settings, programs, log.Write);
        StartNote ??= note;
        DeviceNames = new(settings);
        Audio = new(engine, settings, DeviceNames, log.Write);
        Audio.OnlyForMeEnded += (_, _) => Notices.Show(Texts.OnlyForMe_Ended);
        Audio.Changed += (_, _) =>
        {
            // It says that the user is muted, and what comes after it may repeat it.
            if (!Audio.Microphone.Muted && Notices.Text?.StartsWith(Texts.OnlyForMe_Ended, StringComparison.Ordinal) == true)
            {
                Notices.Dismiss();
            }
        };
        Profiles = new(settings, Audio, () => Mixer, programs, log.Write, game);
        Profiles.Muted += (_, text) => Notices.Show(text);
        Poll = new(engine);
        Devices = new(catalog, settings, DeviceNames);
        Outputs = new(Devices, DeviceNames, Audio, settings, Notices, () => WindowsOutput, log.Write);
        PictureMaker = new(decoders.DrawPicture);
        Session = new(paths.LibraryDirectory, engine, settings, decoders.DecodeSound, PictureMaker, log.Write);
        SessionLog = new(log, engine, Session, TimeProvider.System);
        Playback = new(Session, engine, settings, Audio, Poll, Notices, () => NavigateTo(AppPage.Devices));
        Hotkeys = new(hotkeys, settings, Session, Playback, Audio, () => Mixer, () => VoiceChanging, () => _ = Outputs.SwitchToNextAsync(), OpenMicrophonePage, Notices, tone => tone.Play(engine), log.Write);
        Pictures = new(Session);
        Backups = new(paths.LibraryDirectory, paths.SettingsFilePath, log: log.Write);
    }

    /// <summary>Gets the name and version of the app.</summary>
    public AppInfo Info { get; }

    /// <summary>Gets the data folders.</summary>
    public IAppPaths Paths { get; }

    /// <summary>Gets the log of the app.</summary>
    public AppLog Log { get; }

    /// <summary>Gets what looks for updates, or <see langword="null"/> in a copy that does not update itself.</summary>
    public UpdateCoordinator? Updates { get; init; }

    /// <summary>Gets the entry that starts the app with Windows.</summary>
    public required StartWithWindows StartWithWindows { get; init; }

    /// <summary>Gets a value indicating whether the app runs as administrator.</summary>
    public bool IsElevated { get; init; }

    /// <summary>Gets the settings. Change them with <see cref="SettingsService.Save"/>.</summary>
    public SettingsService Settings { get; }

    /// <summary>
    /// Gets the engine, to read its statistics. Its settings belong to <see cref="Audio"/> and its sounds to
    /// <see cref="Playback"/>.
    /// </summary>
    public IAudioEngine Engine { get; }

    /// <summary>Gets the devices, levels and mutes.</summary>
    public AudioControl Audio { get; }

    /// <summary>Gets the profiles for games.</summary>
    public ProfileControl Profiles { get; }

    /// <summary>Gets what finds the programs to choose from for a profile, the likely games first. It asks Windows, so not on the UI thread.</summary>
    public Func<IReadOnlyList<RunningProgram>> FindPrograms { get; init; } = () => [];

    /// <summary>
    /// Gets or sets the volume of other apps. The composition root sets it before anything uses it; <see cref="Quit"/> ends it.
    /// </summary>
    public IMixer Mixer { get; set; } = new NoMixer();

    /// <summary>
    /// Gets or sets the voice changer. The composition root sets it before anything uses it; <see cref="Quit"/> ends it.
    /// </summary>
    public IVoiceChanging VoiceChanging { get; set; } = new NoVoiceChanging();

    /// <summary>
    /// Gets or sets what fetches the engine of the voice changer. The composition root sets it before anything uses it; <see cref="Quit"/> ends it.
    /// </summary>
    public IEngineFetching EngineFetching { get; set; } = new NoEngineFetching();

    /// <summary>Gets or sets what fetches free voices, or <see langword="null"/> for nothing.</summary>
    public VoiceFetching? VoiceFetching { get; set; }

    /// <summary>Gets the lists of devices.</summary>
    public DeviceLists Devices { get; }

    /// <summary>Gets what changes Windows' default device, or <see langword="null"/> for nothing.</summary>
    public IWindowsOutput? WindowsOutput { get; init; }

    /// <summary>Gets what switches between the user's outputs.</summary>
    public OutputControl Outputs { get; }

    /// <summary>Gets the names to show for devices.</summary>
    public DeviceNames DeviceNames { get; }

    /// <summary>Gets the sound library.</summary>
    public SoundSession Session { get; }

    /// <summary>Gets the commands that play and stop sounds.</summary>
    public Playback Playback { get; }

    /// <summary>Gets the hotkeys.</summary>
    public HotkeyService Hotkeys { get; }

    /// <summary>Gets the timer for what moves.</summary>
    public LivePoll Poll { get; }

    /// <summary>Gets the pictures of sounds.</summary>
    public SoundPictures Pictures { get; }

    /// <summary>Gets what makes pictures small enough for the library.</summary>
    public PictureMaker PictureMaker { get; }

    /// <summary>Gets the short messages at the bottom of the window.</summary>
    public Notices Notices { get; } = new();

    /// <summary>Gets the dialogs.</summary>
    public IDialogs Dialogs { get; }

    /// <summary>Gets what the user should know about how the microphone started, or <see langword="null"/>.</summary>
    public string? StartNote { get; }

    /// <summary>
    /// Gets a value indicating whether a microphone that is silent now is so after the next start, also if the settings
    /// cannot be saved.
    /// </summary>
    public bool IsNextStartSilent => !_guard.HasFailed;

    /// <summary>Gets the backups. They are made and restored before the app starts.</summary>
    public BackupStore Backups { get; }

    /// <summary>Gets what became of a backup that this start was to restore.</summary>
    public BackupStartReport BackupReport { get; init; } = new();

    /// <summary>
    /// Gets or sets what quits the app and starts it again.
    /// </summary>
    public Action? Restarter { get; set; }

    /// <summary>
    /// Quits the app and starts it again.
    /// </summary>
    public void Restart() => Restarter?.Invoke();

    /// <summary>
    /// Gets or sets who shows pages: the main window's view model.
    /// </summary>
    public Action<AppPage>? Navigator { get; set; }

    private SessionLog SessionLog { get; }

    /// <summary>
    /// Shows a page.
    /// </summary>
    public void NavigateTo(AppPage page) => Navigator?.Invoke(page);

    /// <summary>
    /// Does what an <see cref="EndpointAdvice"/> offers.
    /// </summary>
    /// <param name="role">The device it is about.</param>
    /// <param name="action">The action.</param>
    public void Do(EndpointRole role, EndpointAction action)
    {
        switch (action)
        {
            case EndpointAction.Retry:
                Audio.Retry(role);
                break;
            case EndpointAction.ChooseDevice:
                NavigateTo(AppPage.Devices);
                break;
            case EndpointAction.OpenPrivacySettings:
                _ = Dialogs.OpenAsync(MicrophonePrivacy);
                break;
        }
    }

    /// <summary>
    /// Opens the library and starts the engine, both in the background.
    /// </summary>
    public void Start()
    {
        Audio.Start();
        Session.Open();
        Hotkeys.Start();
        Outputs.Start();
        Profiles.Start();
        VoiceChanging.Cue += OnVoiceCue;
        EngineFetching.Changed += OnFetchingChanged;
        _ = (VoiceChanging as VoiceChangerControl)?.StartAsync();
        _ = (EngineFetching as EngineFetching)?.StartAsync();
        _ = VoiceFetching?.CleanAsync();
    }

    private void OpenMicrophonePage() => NavigateTo(AppPage.Microphone);

    private void OnVoiceCue(object? sender, VoiceCue cue)
    {
        if (Settings.Current.Hotkeys.EffectiveMuteTones)
        {
            var tone = cue switch
            {
                VoiceCue.Changed => MuteTone.Changed,

                // Muted, for example because a profile has taken the changed voice away, nobody hears the real one either.
                VoiceCue.Real when !Audio.Microphone.Muted => MuteTone.Real,
                _ => MuteTone.Muted,
            };
            tone.Play(Engine);
        }

        if (cue == VoiceCue.Lost)
        {
            Notices.Show(Texts.VoiceNotice_Lost, Texts.Strip_OpenMicrophone, OpenMicrophonePage);
        }
        else if (Notices.Text == Texts.VoiceNotice_Lost)
        {
            // The engine has come back by itself, or the user has turned it off.
            Notices.Dismiss();
        }
    }

    // It takes minutes, so the user is somewhere else when it ends. When they have stopped it themselves, they know.
    private void OnFetchingChanged(object? sender, EventArgs e)
    {
        var before = _fetchState;
        _fetchState = EngineFetching.State;
        var text = _fetchState switch
        {
            FetchState.None when EngineFetching.IsOwn => Texts.EngineNotice_Ready,
            FetchState.Failed => Texts.EngineNotice_Failed,
            _ => null,
        };
        if (before == FetchState.Running && text is not null)
        {
            Notices.Show(text, Texts.Strip_OpenMicrophone, OpenMicrophonePage);
        }
    }

    /// <summary>
    /// Saves and closes everything, and waits for it, but not longer than the limit. The UI thread is blocked
    /// meanwhile, so nothing here needs it.
    /// </summary>
    /// <param name="limit">How long to wait in all.</param>
    /// <param name="others">What else to do at the same time, each with a name for the log.</param>
    public void Quit(TimeSpan limit, params (string Name, Action Step)[] others)
    {
        VoiceChanging.Cue -= OnVoiceCue;
        EngineFetching.Changed -= OnFetchingChanged;

        // What is on stays on: the next start looks whether the game still runs.
        Profiles.Dispose();

        // This saves the sliders, so it comes before the settings are waited for.
        Hotkeys.Dispose();
        Outputs.Dispose();
        var mixer = Mixer as MixerControl;
        mixer?.Dispose();
        var fetching = EngineFetching as EngineFetching;
        fetching?.Dispose();
        var changer = VoiceChanging as VoiceChangerControl;
        changer?.Dispose();
        Audio.Dispose();
        Playback.Dispose();
        Poll.Dispose();
        Devices.Dispose();
        Session.Dispose();
        Notices.Dismiss();
        SessionLog.Dispose();

        var isSaved = false;
        BoundedQuit.Run(
            limit,
            Log.Write,
            [
                ("the volume of other apps", () =>
                {
                    mixer?.Stop(Timeout.InfiniteTimeSpan);
                    return Task.CompletedTask;
                }),
                ("the hotkeys", () =>
                {
                    _hotkeys.Dispose();
                    return Task.CompletedTask;
                }),
                ("the sound library", Session.CloseAsync),

                // At once, whatever they are doing: an update may replace the program they run.
                ("the decoding processes", () =>
                {
                    _decoders.Dispose();
                    return Task.CompletedTask;
                }),
                // An update may replace the script it runs.
                ("the voice changer", () => changer?.StopAsync() ?? Task.CompletedTask),
                ("the download of its engine", () => fetching?.StopAsync() ?? Task.CompletedTask),
                ("the audio engine", async () => await Engine.DisposeAsync().ConfigureAwait(false)),
                ("the settings", async () =>
                {
                    await Settings.FlushAsync().ConfigureAwait(false);
                    Volatile.Write(ref isSaved, true);
                }),
                .. others.Select(other => (other.Name, new Func<Task>(() =>
                {
                    other.Step();
                    return Task.CompletedTask;
                }))),
            ]);
        if (!Volatile.Read(ref isSaved))
        {
            _guard.KeepForNextStart();
        }
    }
}
