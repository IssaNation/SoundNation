using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// The hotkeys of the app: it keeps what Windows is told in step with the settings and the library, and does
/// what a hotkey is for.
/// </summary>
/// <remarks>
/// <para>On the UI thread only, and its events come there. A press comes from the hotkey thread and is posted
/// before all other work, in order, so that the end of a held one never overtakes its start.</para>
/// <para>The keyboard is not listened to before there is a hotkey, or one is being chosen.</para>
/// </remarks>
internal sealed class HotkeyService : IDisposable
{
    /// <summary>The actions of the program, in the order they are shown and take a chord that is there twice.</summary>
    public static readonly IReadOnlyList<HotkeyAction> Actions = Enum.GetValues<HotkeyAction>();

    private readonly IGlobalHotkeys _hotkeys;
    private readonly SettingsService _settings;
    private readonly SoundSession _session;
    private readonly Playback _playback;
    private readonly AudioControl _audio;
    private readonly Notices _notices;
    private readonly Action<MuteTone> _playTone;
    private readonly Action<string> _log;
    private readonly Dictionary<HotkeyTarget, HotkeyProblem> _problems = [];

    // The chord that holds each sound whose hotkey is down. After a change, the old key may still be let go.
    private readonly Dictionary<SoundId, Chord> _held = [];
    private HotkeyBinding[] _bindings = [];
    private IReadOnlyList<HotkeyConflict> _conflicts = [];
    private object? _capture;
    private bool _started;
    private bool _disposed;

    public HotkeyService(
        IGlobalHotkeys hotkeys,
        SettingsService settings,
        SoundSession session,
        Playback playback,
        AudioControl audio,
        Notices notices,
        Action<MuteTone> playTone,
        Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(playTone);
        ArgumentNullException.ThrowIfNull(log);

        _hotkeys = hotkeys;
        _settings = settings;
        _session = session;
        _playback = playback;
        _audio = audio;
        _notices = notices;
        _playTone = playTone;
        _log = log;
        hotkeys.ActionTriggered += OnActionTriggered;
        hotkeys.Blocked += OnBlocked;
        settings.Changed += OnChanged;
        session.LibraryChanged += OnChanged;
        session.StateChanged += OnChanged;
    }

    /// <summary>
    /// Raised after a hotkey, <see cref="IsPaused"/>, <see cref="Failure"/> or <see cref="BlockedBy"/> changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets why no hotkey works at all, as a sentence, or <see langword="null"/>.
    /// </summary>
    public string? Failure { get; private set; }

    /// <summary>
    /// Gets the last program that kept hotkeys from working because it runs as administrator, such as
    /// "game.exe", or <see langword="null"/>. Reserved hotkeys work there too.
    /// </summary>
    public string? BlockedBy { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user turned hotkeys off.
    /// </summary>
    public bool IsPaused
    {
        get => _settings.Current.Hotkeys.Paused;
        set => _settings.Save(settings => settings with { Hotkeys = settings.Hotkeys with { Paused = value } });
    }

    /// <summary>
    /// Gets or sets what tells whether the user writes in a text box of the app. A key that types only does that then.
    /// </summary>
    public Func<bool> IsTyping { get; set; } = () => false;

    /// <summary>
    /// Gets a value indicating whether anything has a hotkey, whether or not it works now.
    /// </summary>
    public bool HasAny => All().Any(hotkey => !hotkey.Setting.Chord.IsEmpty);

    /// <summary>
    /// Gets the hotkey of something.
    /// </summary>
    /// <param name="target">What it belongs to.</param>
    /// <returns>The hotkey, or <see langword="null"/> if it has none.</returns>
    public HotkeySetting? Get(HotkeyTarget target) => target.Action is { } action
        ? _settings.Current.Hotkeys.Get(action)
        : _session.Snapshot.TryGetSound(target.Sound, out var sound) ? sound.Hotkey : null;

    /// <summary>
    /// Gets why a hotkey does not work as it is set.
    /// </summary>
    /// <param name="target">What it belongs to.</param>
    public HotkeyProblem GetProblem(HotkeyTarget target) => _problems.GetValueOrDefault(target);

    /// <summary>
    /// Finds what has a chord already.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <param name="except">What it is wanted for.</param>
    /// <returns>What has it, or <see langword="null"/>.</returns>
    public HotkeyTarget? FindOwner(Chord chord, HotkeyTarget except)
    {
        foreach (var (target, setting) in All())
        {
            if (target != except && setting.Chord == chord)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets what a hotkey belongs to in words: the action, or the sound's name.
    /// </summary>
    public string NameOf(HotkeyTarget target) => target.Action switch
    {
        HotkeyAction.StopAll => Texts.Common_StopAllSounds,
        HotkeyAction.MuteMicrophone => Texts.Hotkeys_MuteMicrophone,
        HotkeyAction.HearYourself => Texts.Common_HearYourself,
        HotkeyAction.Pause => Texts.Hotkeys_Pause,
        _ => _session.Snapshot.TryGetSound(target.Sound, out var sound) ? sound.Name : Texts.Hotkey_UnknownSound,
    };

    /// <summary>
    /// Sets a hotkey and takes it from whatever has it already.
    /// </summary>
    /// <param name="target">What it belongs to.</param>
    /// <param name="hotkey">The hotkey, or <see langword="null"/> for none.</param>
    /// <returns>Whether it was set. If not, the sound is gone, or a sound would have to be changed and cannot be; see
    /// <see cref="SoundSession.EditObstacle"/>.</returns>
    public bool Set(HotkeyTarget target, HotkeySetting? hotkey)
    {
        if (target.Action is null && !_session.Snapshot.TryGetSound(target.Sound, out _))
        {
            return false;
        }

        // What a newer version stored with it stays.
        var before = Get(target);
        if (hotkey is not null && before is not null)
        {
            hotkey = before with { Keys = hotkey.Keys, Reserved = hotkey.Reserved };
        }

        var chord = hotkey?.Chord ?? default;

        // Two can have the same one only if the file says so. Another choice about it is no reason to take it away.
        var others = chord.IsEmpty || chord == before?.Chord ? [] : All().Where(other => other.Target != target && other.Setting.Chord == chord).Select(other => other.Target).ToList();
        var sounds = others.Append(target).Where(changed => changed.Action is null).Select(changed => changed.Sound).ToList();
        if (sounds.Count > 0 && !_session.TryEdit(library => sounds.ForEach(sound => library.SetSoundHotkey(sound, sound == target.Sound ? hotkey : null))))
        {
            return false;
        }

        var actions = others.Append(target).Where(changed => changed.Action is not null).ToList();
        if (actions.Count > 0)
        {
            _settings.Save(settings => settings with
            {
                Hotkeys = actions.Aggregate(settings.Hotkeys, (hotkeys, changed) => hotkeys.With(changed.Action!.Value, changed == target ? hotkey : null)),
            });
        }

        return true;
    }

    /// <summary>
    /// Lets the user press a chord. No hotkey goes off until the capture is disposed. A new one ends the one before.
    /// </summary>
    /// <param name="captured">Called on the UI thread with each chord that is pressed.</param>
    /// <returns>The capture, or <see langword="null"/> if the keyboard cannot be listened to; see <see cref="Failure"/>.</returns>
    public IDisposable? BeginCapture(Action<Chord> captured)
    {
        ArgumentNullException.ThrowIfNull(captured);

        var capture = new Capture(this);
        try
        {
            EnsureStarted();
            _capture = capture;
            _hotkeys.BeginCapture(chord => Dispatcher.UIThread.Post(
                () =>
                {
                    if (_capture == capture)
                    {
                        captured(chord);
                    }
                },
                DispatcherPriority.Input));
            return capture;
        }
        catch (Exception exception)
        {
            _capture = null;
            Fail(exception);
            return null;
        }
    }

    /// <summary>
    /// Begins to follow the settings and the library.
    /// </summary>
    public void Start() => Update();

    /// <summary>
    /// Lets no hotkey do anything any more. Whoever made the hotkeys disposes them, which may take a moment.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hotkeys.ActionTriggered -= OnActionTriggered;
        _hotkeys.Blocked -= OnBlocked;
        _settings.Changed -= OnChanged;
        _session.LibraryChanged -= OnChanged;
        _session.StateChanged -= OnChanged;
    }

    // The program's own first, so that a sound never takes the hotkey that stops it.
    private IEnumerable<(HotkeyTarget Target, HotkeySetting Setting)> All()
    {
        foreach (var action in Actions)
        {
            if (_settings.Current.Hotkeys.Get(action) is { } setting)
            {
                yield return (action, setting);
            }
        }

        foreach (var sound in _session.Snapshot.Sounds)
        {
            if (sound.Hotkey is { } setting)
            {
                yield return (sound.Id, setting);
            }
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        if (_disposed)
        {
            return;
        }

        var wanted = new List<HotkeyBinding>();
        foreach (var (target, setting) in All())
        {
            // Turned off, only the hotkey that turns them on again works.
            if (setting.Chord is { IsEmpty: false } chord && (!IsPaused || target == HotkeyAction.Pause))
            {
                wanted.Add(new(target.ActionId, chord, setting.Reserved && GlobalHotkeys.CanReserve(chord)));
            }
        }

        // Most changes of the settings and the library are not about hotkeys.
        if (!wanted.SequenceEqual(_bindings))
        {
            _bindings = [.. wanted];
            var map = HotkeyMap.Create(wanted, out _conflicts);
            Tell(() =>
            {
                if (map.Count > 0)
                {
                    EnsureStarted();
                }

                return _hotkeys.SetMap(map);
            });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Tell(Func<IReadOnlyList<HotkeyReservation>> tell)
    {
        try
        {
            var reservations = tell();
            _problems.Clear();
            foreach (var reservation in reservations.Where(reservation => reservation.Result != HotkeyReservationResult.Reserved))
            {
                _problems[HotkeyTarget.Parse(reservation.ActionId)] =
                    reservation.Result == HotkeyReservationResult.InUse ? HotkeyProblem.HeldElsewhere : HotkeyProblem.NotReserved;
            }

            foreach (var conflict in _conflicts)
            {
                _problems[HotkeyTarget.Parse(conflict.Binding.ActionId)] = HotkeyProblem.Duplicate;
            }
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    private void EnsureStarted()
    {
        if (!_started)
        {
            _hotkeys.Start();
            _started = true;
        }
    }

    private void Fail(Exception exception)
    {
        _log($"Hotkeys do not work: {AppLog.Describe(exception)}.");
        Failure = Texts.Hotkey_Failure;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnBlocked(object? sender, ForegroundProcessInfo process) => Dispatcher.UIThread.Post(() =>
    {
        if (!_disposed && process.ProcessName is { } name && name != BlockedBy)
        {
            BlockedBy = name;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    });

    // On the hotkey thread.
    private void OnActionTriggered(in HotkeyActionEvent action)
    {
        var (binding, isPressed) = (action.Binding, action.IsPressed);
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_disposed)
                {
                    return;
                }

                if (isPressed)
                {
                    Press(binding);
                }
                else
                {
                    Release(binding);
                }
            },
            DispatcherPriority.Send);
    }

    private void Press(HotkeyBinding binding)
    {
        // It may have been on its way while hotkeys were turned off, changed, or began to be chosen.
        if (_capture is not null || !_bindings.Contains(binding))
        {
            return;
        }

        // Whoever writes a name with a K in it does not mean the hotkey K.
        if (IsTyping() && (binding.Chord.Risk == ChordRisk.CommonKey || (binding.Chord.Risk == ChordRisk.AltGrCharacter && TypedCharacters.IsTypedBy(binding.Chord))))
        {
            return;
        }

        var target = HotkeyTarget.Parse(binding.ActionId);
        if (target.Action is { } action)
        {
            Do(action);
            return;
        }

        // Where the release may not arrive, a sound that plays while its key is held is stopped by the next press.
        var isHeld = !(binding.Reserved && _hotkeys.IsBlocked);
        _held.Remove(target.Sound);
        if (isHeld)
        {
            _held.Add(target.Sound, binding.Chord);
        }

        _playback.Press(target.Sound, isHeld);
    }

    private void Release(HotkeyBinding binding)
    {
        if (HotkeyTarget.Parse(binding.ActionId) is { Action: null, Sound: var sound }
            && _held.TryGetValue(sound, out var chord) && chord == binding.Chord)
        {
            _held.Remove(sound);
            _playback.Release(sound);
        }
    }

    private void Do(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.StopAll:
                _playback.StopAll();
                break;
            case HotkeyAction.MuteMicrophone when !_audio.IsMicrophoneOn:
                _notices.Show(Texts.Hotkey_NothingToMute);
                break;

            // While the setup tries the microphone it is muted anyway, and what the user chooses there counts.
            case HotkeyAction.MuteMicrophone when _audio.Trial is null:
                var isMuted = !_audio.Microphone.Muted;
                _audio.SetMuted(EngineChannel.Microphone, isMuted);
                if (_settings.Current.Hotkeys.EffectiveMuteTones)
                {
                    _playTone(isMuted ? MuteTone.Muted : MuteTone.Unmuted);
                }

                break;
            case HotkeyAction.HearYourself when _audio.Trial is null:
                _audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, _audio.Microphone.Me > 0 ? 0 : 1);
                break;
            case HotkeyAction.Pause:
                IsPaused = !IsPaused;
                break;
        }
    }

    private void EndCapture(Capture capture)
    {
        if (_capture != capture)
        {
            return;
        }

        _capture = null;
        if (!_disposed)
        {
            Tell(() => _hotkeys.EndCapture());

            // Windows was not asked for the hotkeys that were set meanwhile, so what is wrong with them is known only now.
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Capture(HotkeyService service) : IDisposable
    {
        public void Dispose() => service.EndCapture(this);
    }
}
