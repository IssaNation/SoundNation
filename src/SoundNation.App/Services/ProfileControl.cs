using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.App.Profiles;
using SoundNation.App.Settings;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Services;

/// <summary>
/// The user's profiles: turns them on and off, by hand and with their games, and changes them. What they are is in <see cref="ProfilesSettings"/>.
/// </summary>
/// <remarks>
/// <para>On the UI thread only. Everything that shows or uses a volume, an effect or a board follows the settings, so it follows a profile too.
/// So does the output; see <see cref="OutputControl"/>.</para>
/// <para><b>Games.</b> A process of a program with a profile becomes <i>the game</i> once its window has been in front for
/// <see cref="SettleTime"/>, and its profile goes on. It stays the game until it has ended, or until another one takes its place; Windows is
/// asked every <see cref="CheckTime"/>. After it comes what the user chose last. A choice by hand while there is a game counts more than that
/// process for as long as it runs: it is remembered, and does not become the game again.</para>
/// <para><b>The voice changer.</b> When a switch turns it off and the user did not choose the profile by hand, the microphone is muted: they
/// may be talking, and nobody is to hear their real voice without their knowing it.</para>
/// <para>Nothing of this is stored but which profile is on. While the setup tries devices, none goes on or off by itself, and the window in
/// front is only looked at while there is a profile with a program.</para>
/// </remarks>
internal sealed class ProfileControl : IDisposable
{
    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly Func<IMixer> _mixer;
    private readonly IProgramWatcher _programs;
    private readonly Action<string> _log;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _check = new() { Interval = TimeSpan.FromSeconds(5) };

    // Those that the user turned the profile of off by hand, with that profile's ID.
    private readonly List<(ProgramProcess Process, string Profile)> _overruled = [];
    private ProfilesSettings _shown;

    // The game, and what will be it if it stays in front.
    private ProgramProcess? _game;
    private ProgramProcess? _next;

    // Why a profile goes on or off now, for the log.
    private string _reason = "";
    private bool _isStarted;
    private bool _isListening;
    private bool _isDisposed;

    /// <param name="settings">The settings, with the profiles.</param>
    /// <param name="audio">Saves its sliders before a switch, and mutes the microphone where a switch ends "Only for me".</param>
    /// <param name="mixer">Gets the mixer, which saves its sliders too.</param>
    /// <param name="programs">Finds the games.</param>
    /// <param name="log">Records an event. It never gets the name of a profile or a program.</param>
    /// <param name="game">The game that <see cref="ApplyAtStart"/> found.</param>
    public ProfileControl(SettingsService settings, AudioControl audio, Func<IMixer> mixer, IProgramWatcher programs, Action<string> log, ProgramProcess? game)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(mixer);
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(log);

        _settings = settings;
        _audio = audio;
        _mixer = mixer;
        _programs = programs;
        _log = log;
        _game = game;
        _shown = Visible;
        _settle.Tick += (_, _) => Settle();
        _check.Tick += (_, _) => Check();
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>
    /// Raised after a profile was added, changed, deleted, or turned on or off.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised after the microphone was muted, with what to tell the user: it is another one now, and they could not be heard with the one
    /// before, or their real voice would be heard in place of the changed one.
    /// </summary>
    public event EventHandler<string>? Muted;

    /// <summary>Gets the profiles, in the order they were made.</summary>
    public ImmutableArray<ProfileSettings> All => _settings.Current.Profiles.Items;

    /// <summary>Gets the profile that is on, or <see langword="null"/> while it is "Everyday".</summary>
    public ProfileSettings? Active => _settings.Current.Profiles.Find(_settings.Current.Profiles.Active);

    /// <summary>Gets the profile the user chose by hand last, which is on again after a game, or <see langword="null"/> for "Everyday".</summary>
    public ProfileSettings? Chosen => _settings.Current.Profiles.Find(_settings.Current.Profiles.Chosen);

    /// <summary>Gets a value indicating whether the active profile is on because of a game and not because the user chose it.</summary>
    public bool IsOnForGame => Active is { } active && active.Id != Chosen?.Id;

    /// <summary>Gets or sets how long a window has to be in front until the profile of its program goes on.</summary>
    internal TimeSpan SettleTime
    {
        get => _settle.Interval;
        set => _settle.Interval = value;
    }

    /// <summary>Gets or sets the time between two looks whether a game still runs.</summary>
    internal TimeSpan CheckTime
    {
        get => _check.Interval;
        set => _check.Interval = value;
    }

    /// <summary>Gets a value indicating whether a game is in front whose profile goes on soon.</summary>
    internal bool IsSettling => _settle.IsEnabled;

    /// <summary>Gets a value indicating whether it is looked at whether a game still runs.</summary>
    internal bool IsChecking => _check.IsEnabled;

    // What the output has to take back is of no interest to those who show profiles.
    private ProfilesSettings Visible => _settings.Current.Profiles with { Output = null };

    // While the setup tries devices, it has the say.
    private bool IsHeldBack => _audio.Trial is not null || !_settings.Current.Setup.Completed;

    private bool IsToListen => _isStarted && !_isDisposed && _settings.Current.Setup.Completed && All.Any(profile => !profile.Programs.IsEmpty);

    /// <summary>
    /// Goes back to the profile the user chose if the last run ended while the one of a game was on, and the game does not run any more. Call
    /// it once, before anything uses the settings. Another microphone is muted then: nobody knows whether the user was heard with the one before.
    /// The microphone is muted too if others would get the real voice in place of the changed one.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="programs">Finds the game. It is only asked if the profile of one is on.</param>
    /// <param name="log">Records an event.</param>
    /// <returns>The game, if it runs, and what to tell the user if the microphone was live before and is muted now.</returns>
    public static (ProgramProcess? Game, string? Note) ApplyAtStart(SettingsService settings, IProgramWatcher programs, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(log);

        var profiles = settings.Current.Profiles;
        if (profiles.Active == profiles.Find(profiles.Chosen)?.Id)
        {
            return default;
        }

        if (profiles.Find(profiles.Active) is { Programs: { IsEmpty: false } names } && programs.FindRunning(names) is { } game)
        {
            return (game, null);
        }

        var before = settings.Current;
        settings.Save(settings =>
        {
            var changed = ProfileSwitch.To(settings, settings.Profiles.Chosen);
            return ProfileSwitch.MuteIfReal(settings, ProfileSwitch.MuteIfAnother(settings, changed));
        });
        log(Describe(settings.Current.Profiles, "at the start, because the game does not run any more"));
        if (before.Audio.MicrophoneMix.Muted || !settings.Current.Audio.MicrophoneMix.Muted)
        {
            return default;
        }

        return (null, ProfileSwitch.BringsRealVoice(before, settings.Current) ? Texts.Start_RealVoice : Texts.Start_AnotherMicrophone);
    }

    /// <summary>
    /// Begins to follow the games.
    /// </summary>
    public void Start()
    {
        _isStarted = true;
        Follow();
    }

    /// <summary>
    /// Ends it. What is on stays on: the next start looks whether the game still runs.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _settings.Changed -= OnSettingsChanged;
        _settle.Stop();
        _check.Stop();
        Listen();
    }

    /// <summary>
    /// Tells whether what the user changes in a part now belongs to the active profile and not to "Everyday".
    /// </summary>
    /// <param name="part">The part.</param>
    public bool IsOwn(ProfilePart part) => Active?.Keeps(part) == true;

    /// <summary>
    /// Turns a profile on because the user wants it. It stays until they choose another one; a game with a profile only interrupts it.
    /// </summary>
    /// <param name="id">The profile's ID, or <see langword="null"/> for "Everyday".</param>
    public void Choose(string? id)
    {
        id = _settings.Current.Profiles.Find(id)?.Id;
        foreach (var process in new[] { _game, _next })
        {
            if (process is not null && FindProfile(process) is { } own && own != id)
            {
                _overruled.Add((process, own));
            }
        }

        if (_game is not null && IsOverruled(_game))
        {
            _game = null;
        }

        // It may be the game again, without coming to the front.
        _game ??= _overruled.Find(other => other.Profile == id).Process;
        _overruled.RemoveAll(other => other.Profile == id);
        _next = null;
        Change(settings => ProfileSwitch.Choose(settings, id), "by hand", isByHand: true);
        Follow();
    }

    /// <summary>
    /// Makes a profile that keeps the volumes for itself. It does not go on yet.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="programs">The programs that turn it on; see <see cref="ProfileSettings.Programs"/>. Another profile that has one loses it.</param>
    /// <returns>Its ID.</returns>
    public string Create(string name, params ImmutableArray<string> programs) => Create(name, programs, settings => settings);

    /// <summary>
    /// Tells whether a profile has a name already, or "Everyday" does.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="except">The ID of a profile that may have it.</param>
    public bool IsTaken(string name, string? except = null) =>
        All.Where(profile => profile.Id != except).Append(null).Any(profile => string.Equals(ProfileTexts.NameOf(profile), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds a name for a new profile that no other one has.
    /// </summary>
    /// <param name="name">What it is to be called, such as the name of a program. A number follows if that is taken.</param>
    public string FindFreeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        name = name.Trim();
        var free = Cut("");
        for (var number = 2; IsTaken(free); number++)
        {
            free = Cut($" ({number})");
        }

        return free;

        string Cut(string end) => name.Length + end.Length > NameDialog.MaxLength ? name[..(NameDialog.MaxLength - end.Length)].TrimEnd() + end : name + end;
    }

    /// <summary>
    /// Makes a profile for a program, as the other method does, and notes how to show it.
    /// </summary>
    public void Create(string name, RunningProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        Create(name, [program.Key], settings => ProfileSwitch.Describe(settings, program));
    }

    /// <summary>
    /// Gives a profile one more program. Another profile that has it loses it.
    /// </summary>
    public void AddProgram(string id, RunningProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        Change(settings => settings.Profiles.Find(id) is { } profile
            ? ProfileSwitch.Describe(ProfileSwitch.SetPrograms(settings, id, profile.Programs.Add(program.Key)), program)
            : settings);
    }

    /// <summary>
    /// Gives a profile another name.
    /// </summary>
    public void Rename(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Change(settings => ProfileSwitch.Change(settings, id, profile => profile with { Name = name.Trim() }));
    }

    /// <summary>
    /// Sets the programs that turn a profile on. Another profile that has one of them loses it.
    /// </summary>
    public void SetPrograms(string id, ImmutableArray<string> programs) => Change(settings => ProfileSwitch.SetPrograms(settings, id, programs));

    /// <summary>
    /// Sets whether a profile keeps a part for itself. What it had for it before comes back.
    /// </summary>
    public void SetOwn(string id, ProfilePart part, bool isOwn) => Change(settings => ProfileSwitch.SetOwn(settings, id, part, isOwn));

    /// <summary>
    /// Sets the device the output switches to while a profile is on.
    /// </summary>
    /// <param name="id">The profile's ID.</param>
    /// <param name="device">The device, or <see langword="null"/> to leave the output as it is.</param>
    public void SetPlayOn(string id, AudioDeviceChoice? device) => Change(settings => ProfileSwitch.Change(settings, id, profile => profile with { PlayOn = device }));

    /// <summary>
    /// Deletes a profile. If it is on, the one the user chose last goes on.
    /// </summary>
    public void Delete(string id) => Change(settings => ProfileSwitch.Remove(settings, id), "because the profile before was deleted");

    /// <summary>
    /// Turns the profile on of the program that has been in front for long enough.
    /// </summary>
    internal void Settle()
    {
        _settle.Stop();
        if (_isDisposed)
        {
            return;
        }

        if (_next is null || _programs.FindInFront()?.Process != _next)
        {
            Look();
        }
        else if (IsHeldBack)
        {
            _settle.Start();
        }
        else
        {
            BeginGame(_next);
        }
    }

    /// <summary>
    /// Looks whether the games still run, and turns the profile off of one that has ended.
    /// </summary>
    internal void Check()
    {
        if (_isDisposed)
        {
            return;
        }

        _overruled.RemoveAll(other => !_programs.IsRunning(other.Process));
        if (_game is not null && !IsHeldBack && !_programs.IsRunning(_game))
        {
            EndGame("because the game has ended");
        }

        Follow();
    }

    private static string Describe(ProfilesSettings profiles, string reason) => profiles.Find(profiles.Active) is { } profile
        ? $"Profile {profiles.Items.IndexOf(profile) + 1} of {profiles.Items.Length} is on now, {reason}."
        : $"Everyday is on now, {reason}.";

    // By what its program is called, as the mixer knows it too.
    private string? FindProfile(ProgramProcess process) => _settings.Current.Profiles.FindByProgram(AppSorting.Identify(process.Path, _ => false).Key)?.Id;

    private bool IsOverruled(ProgramProcess process) => _overruled.Exists(other => other.Process == process);

    // Brings everything in line with the settings: the user may have changed or deleted the profile of a game.
    private void Follow()
    {
        if (_isDisposed)
        {
            return;
        }

        Listen();
        _overruled.RemoveAll(other => FindProfile(other.Process) != other.Profile);
        if (_game is not null && !IsHeldBack)
        {
            if (FindProfile(_game) is { } id)
            {
                TurnOn(id, "because the game belongs to it now");
            }
            else
            {
                EndGame("because the game has no profile any more");
            }
        }

        Look();
        _check.IsEnabled = _isStarted && (_game is not null || _overruled.Count > 0);
    }

    private void Listen()
    {
        if (IsToListen == _isListening)
        {
            return;
        }

        _isListening = !_isListening;
        if (_isListening)
        {
            _programs.ForegroundChanged += OnForegroundChanged;
        }
        else
        {
            _programs.ForegroundChanged -= OnForegroundChanged;
        }
    }

    private void OnForegroundChanged(object? sender, EventArgs e) => Look();

    // Looks who is in front, and gives them the time to stay there.
    private void Look()
    {
        var next = FindNext();
        if (next == _next && _settle.IsEnabled == (next is not null))
        {
            // Another window of the same program. Its time goes on.
            return;
        }

        _next = next;
        _settle.Stop();
        if (next is not null)
        {
            _settle.Start();
        }
    }

    private ProgramProcess? FindNext() =>
        _isListening && _programs.FindInFront()?.Process is { } front && front != _game && !IsOverruled(front) && FindProfile(front) is not null ? front : null;

    private void BeginGame(ProgramProcess game)
    {
        _game = game;
        _next = null;
        TurnOn(FindProfile(game), "because a game came to the front");
        Follow();
    }

    private void EndGame(string reason)
    {
        _game = null;
        if (FindNext() is { } next)
        {
            // At once, so that nothing is switched there and back.
            BeginGame(next);
        }
        else
        {
            TurnOn(_settings.Current.Profiles.Chosen, reason);
        }
    }

    // A slider that still moves is only saved if there is something to do.
    private void TurnOn(string? id, string reason)
    {
        if (_settings.Current.Profiles.Find(id)?.Id != _settings.Current.Profiles.Active)
        {
            Change(settings => ProfileSwitch.To(settings, id), reason);
        }
    }

    private string Create(string name, ImmutableArray<string> programs, Func<AppSettings, AppSettings> describe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var profile = new ProfileSettings { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Programs = programs, OwnVolumes = true };
        Change(settings => describe(ProfileSwitch.Add(settings, profile)));
        return profile.Id;
    }

    // A slider that was moved a moment ago counts for the profile that was on then. Only a choice by hand may bring the real voice back: who
    // deletes a profile, or takes the voice changer out of it, need not think of that.
    private void Change(Func<AppSettings, AppSettings> change, string reason = "", bool isByHand = false)
    {
        var (before, settings) = (_reason, _settings.Current);
        var (wasMuted, wasOnlyForMe) = (_audio.Microphone.Muted, _audio.IsOnlyForMe);
        _reason = reason;
        _mixer().SaveSliders();
        _audio.ChangeTogether(isByHand ? change : settings => ProfileSwitch.MuteIfReal(settings, change(settings)));
        _reason = before;

        // If this has ended "Only for me", the user is told that they are muted already.
        if (!wasMuted && _audio.Microphone.Muted && _audio.IsOnlyForMe == wasOnlyForMe)
        {
            var isReal = !isByHand && ProfileSwitch.BringsRealVoice(settings, _settings.Current);
            Muted?.Invoke(this, isReal ? Texts.ProfileNotice_RealVoice : Texts.ProfileNotice_Muted);
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (Visible is var profiles && profiles != _shown)
        {
            var before = _shown;
            _shown = profiles;
            if (profiles.Active != before.Active)
            {
                _log(Describe(profiles, _reason));
            }

            Changed?.Invoke(this, EventArgs.Empty);
            Follow();
        }
        else if (IsToListen != _isListening)
        {
            Follow();
        }
    }
}
