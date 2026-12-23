using System.Collections.Immutable;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// The commands that play and stop sounds. They wake the poll, and say in a notice why a sound did not play.
/// </summary>
/// <remarks>On the UI thread only. None of them waits. Before the library is open they do nothing.</remarks>
internal sealed class Playback : IDisposable
{
    private readonly SoundSession _session;
    private readonly IAudioEngine _engine;
    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly LivePoll _poll;
    private readonly Notices _notices;
    private readonly Action _chooseDevices;

    // The request that counts for each sound that is being loaded to play, and its number.
    private readonly Dictionary<(SoundId Id, bool IsPreview), (Task<SoundPlayResult> Later, long Start)> _loading = [];

    // Each time a sound is started has a number of its own, from before it plays until it is over.
    private long _lastStart;

    // The sounds whose hotkey is held and that stop when it is let go.
    private readonly HashSet<SoundId> _held = [];
    private readonly UiRefresh _refresh;

    /// <param name="session">The library and its player.</param>
    /// <param name="engine">The engine.</param>
    /// <param name="settings">Whether sounds play one at a time.</param>
    /// <param name="audio">Told to keep the microphone silent while a sound that asks for it plays.</param>
    /// <param name="poll">Woken when something starts.</param>
    /// <param name="notices">Told why a sound did not play.</param>
    /// <param name="chooseDevices">Shows the page where devices are chosen.</param>
    public Playback(
        SoundSession session,
        IAudioEngine engine,
        SettingsService settings,
        AudioControl audio,
        LivePoll poll,
        Notices notices,
        Action chooseDevices)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(chooseDevices);

        _session = session;
        _engine = engine;
        _settings = settings;
        _audio = audio;
        _poll = poll;
        _notices = notices;
        _chooseDevices = chooseDevices;
        _refresh = new(FollowVoices);
        engine.EventRaised += OnEventRaised;
        engine.EndpointStatusChanged += OnEndpointStatusChanged;
        session.LibraryChanged += OnLibraryChanged;
    }

    /// <summary>
    /// Raised after <see cref="IsLoading"/> or, because a preview is loading, <see cref="IsPreviewing"/> changed for a sound.
    /// </summary>
    public event EventHandler<SoundId>? LoadingChanged;

    /// <summary>
    /// Raised after a sound started, ended, was paused or went on, also while the window is hidden.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when it is known what came of <see cref="Preview"/>: why the user hears nothing, or
    /// <see langword="null"/>. The notices say it too.
    /// </summary>
    public event Action<SoundId, string?>? Previewed;

    /// <summary>
    /// Gets whether a sound was asked for and is still being loaded. It starts by itself if that is quick.
    /// </summary>
    public bool IsLoading(SoundId id, bool isPreview = false) => _loading.ContainsKey((id, isPreview));

    /// <summary>
    /// Gets whether a sound plays, is paused or is about to start, other than to try it out.
    /// </summary>
    public bool IsPlaying(SoundId id) =>
        IsLoading(id) || Voices(id).Any(voice => !LibrarySoundPlayer.IsPreview(voice.Tag));

    /// <summary>
    /// Gets whether a sound plays for the user alone, to try it out, or is about to.
    /// </summary>
    public bool IsPreviewing(SoundId id) =>
        IsLoading(id, isPreview: true) || Voices(id).Any(voice => LibrarySoundPlayer.IsPreview(voice.Tag));

    /// <summary>
    /// Does what a click on a sound's tile or a press of its hotkey does. What that is while the sound plays,
    /// the sound's <see cref="PlayMode"/> says.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="isHeld">Whether <see cref="Release"/> will follow. Without it, a sound that plays while its hotkey is
    /// held is started by one press and stopped by the next.</param>
    public void Press(SoundId id, bool isHeld = false)
    {
        if (_session.Player is null || !_session.Snapshot.TryGetSound(id, out var sound))
        {
            return;
        }

        _held.Remove(id);
        var mode = sound.EffectivePlay.Mode;
        if (mode == PlayMode.Hold && isHeld)
        {
            _held.Add(id);
            Start(sound, SoundStops.Itself);
            return;
        }

        var voices = Voices(id).Where(voice => !LibrarySoundPlayer.IsPreview(voice.Tag)).ToList();
        if (mode is PlayMode.Restart or PlayMode.Overlap || (voices.Count == 0 && !IsLoading(id)))
        {
            // Trying the sound out ends when it is played.
            Start(sound, mode == PlayMode.Restart || voices.Count == 0 ? SoundStops.Itself : SoundStops.None);
        }
        else if (mode != PlayMode.Pause || voices.Count == 0)
        {
            Stop(id);
        }
        else if (voices.Exists(voice => voice.State == VoicePlayState.Playing))
        {
            voices.ForEach(voice => _engine.PauseSound(voice.Voice));
            FollowVoices();
        }
        else
        {
            if (StopsOf(sound).HasFlag(SoundStops.Others))
            {
                _session.Player.StopOthers(id);
            }

            voices.ForEach(voice => SilenceBefore(sound, _session.Player.GetStart(voice.Voice)));
            voices.ForEach(voice => _engine.ResumeSound(voice.Voice));
            FollowVoices();
        }
    }

    /// <summary>
    /// Tells that a hotkey pressed with <see cref="Press"/> was let go.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void Release(SoundId id)
    {
        if (_held.Remove(id))
        {
            Stop(id);
        }
    }

    /// <summary>
    /// Plays a sound as its settings say, also when it plays already.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void Play(SoundId id)
    {
        if (_session.Snapshot.TryGetSound(id, out var sound))
        {
            Start(sound, SoundStops.None);
        }
    }

    /// <summary>
    /// Plays a sound once for the user alone, or stops that again. Other sounds go on.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="likeThis">The sound with another volume, loudness choice or trim, to try them before they are saved.</param>
    public void Preview(SoundId id, Sound? likeThis = null)
    {
        if (IsPreviewing(id))
        {
            StopPreview(id);
        }
        else if (_session.Player is { } player)
        {
            Follow((id, true), start: 0, player.Preview(id, likeThis));
        }
    }

    /// <summary>
    /// Stops what <see cref="Preview"/> started. The sound goes on for others if it plays for them too.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void StopPreview(SoundId id)
    {
        _session.Player?.StopPreview(id);
        EndLoading((id, true));
        FollowVoices();
    }

    /// <summary>
    /// Stops a sound with a short fade, and does not start it if it is still being loaded.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void Stop(SoundId id)
    {
        _held.Remove(id);
        _session.Player?.Stop(id);
        EndLoading((id, false));
        EndLoading((id, true));
        FollowVoices();
    }

    /// <summary>
    /// Stops everything, also the sounds that are still being loaded to start.
    /// </summary>
    public void StopAll()
    {
        if (_session.Player is { } player)
        {
            player.StopAll();
        }
        else
        {
            _engine.StopAllSounds();
        }

        foreach (var key in _loading.Keys.ToList())
        {
            EndLoading(key);
        }

        _held.Clear();
        FollowVoices();
    }

    /// <summary>Pauses one voice; see <see cref="LiveFrame.Voices"/>.</summary>
    /// <param name="voice">The voice.</param>
    public void Pause(VoiceId voice)
    {
        _engine.PauseSound(voice);
        FollowVoices();
    }

    /// <summary>Goes on with a paused voice.</summary>
    /// <param name="voice">The voice.</param>
    public void Resume(VoiceId voice)
    {
        if (Array.Find(Voices(), playing => playing.Voice == voice) is var paused
            && paused.PlayingOn.HasFlag(AudioOutputs.Others)
            && TryGetSound(paused.Tag, out var id)
            && _session.Snapshot.TryGetSound(id, out var sound))
        {
            SilenceBefore(sound, _session.Player!.GetStart(voice));
        }

        _engine.ResumeSound(voice);
        FollowVoices();
    }

    /// <summary>
    /// Gets the sound a voice belongs to.
    /// </summary>
    /// <param name="tag">The voice's <see cref="VoiceInfo.Tag"/>.</param>
    /// <param name="id">The sound. It may have been removed since.</param>
    /// <returns>Whether it is one of the library's.</returns>
    public bool TryGetSound(long tag, out SoundId id)
    {
        id = default;
        return _session.Player?.TryGetSound(tag, out id) == true;
    }

    /// <summary>
    /// Stops following the engine. What plays goes on.
    /// </summary>
    public void Dispose()
    {
        _engine.EventRaised -= OnEventRaised;
        _engine.EndpointStatusChanged -= OnEndpointStatusChanged;
        _session.LibraryChanged -= OnLibraryChanged;
        _refresh.Dispose();
    }

    private void OnEventRaised(object? sender, EngineEvent engineEvent) => _refresh.Request();

    private void OnEndpointStatusChanged(object? sender, EndpointStatus status) => _refresh.Request();

    private void OnLibraryChanged(object? sender, EventArgs e) => FollowVoices();

    private IEnumerable<VoiceInfo> Voices(SoundId id) =>
        _session.Player?.GetVoices(id).Where(voice => voice.State != VoicePlayState.Ending) ?? [];

    private SoundStops StopsOf(Sound sound) =>
        _settings.Current.Sounds.OneAtATime ? SoundStops.All : sound.EffectivePlay.StopOthers ? SoundStops.Others : SoundStops.None;

    private void Start(Sound sound, SoundStops stops)
    {
        if (_session.Player is not { } player)
        {
            return;
        }

        var play = sound.EffectivePlay;
        stops |= StopsOf(sound);
        var outputs = play.Audience switch
        {
            SoundAudience.Me => AudioOutputs.Me,
            SoundAudience.Others => AudioOutputs.Others,
            _ => AudioOutputs.Both,
        };
        var start = ++_lastStart;
        SilenceBefore(sound, start);
        Follow((sound.Id, false), start, player.Play(sound.Id, outputs, play.Loop, stops: stops, start: start));
    }

    private void Follow((SoundId Id, bool IsPreview) key, long start, SoundPlayResult result)
    {
        if (result.Later is { } later)
        {
            _loading[key] = (later, start);
            LoadingChanged?.Invoke(this, key.Id);
            _ = FinishAsync(key, later);
        }
        else
        {
            // Asking again took a request back that was still loading.
            EndLoading(key);
            Report(key, result);
        }

        FollowVoices();
    }

    private VoiceInfo[] Voices()
    {
        var voices = new VoiceInfo[LivePoll.MaxVoices];
        return voices[.._engine.GetVoices(voices)];
    }

    // Before the sound starts or goes on, so that not a moment of the microphone is heard with it. FollowVoices
    // takes it back if the sound did not start.
    private void SilenceBefore(Sound sound, long start) =>
        _audio.SilencingStarts = CanSilence(sound) ? _audio.SilencingStarts.Add(start) : _audio.SilencingStarts;

    private static bool CanSilence(Sound sound) => sound.EffectivePlay is { MuteMicrophone: true, Audience: not SoundAudience.Me };

    // What follows from which sounds play now. One that is being loaded counts too, because the player starts it
    // by itself on another thread.
    private void FollowVoices()
    {
        _audio.SilencingStarts =
        [
            .. Voices()
                .Where(voice => voice.State == VoicePlayState.Playing && voice.PlayingOn.HasFlag(AudioOutputs.Others))
                .Select(voice => (Id: TryGetSound(voice.Tag, out var id) ? id : default, Start: _session.Player?.GetStart(voice.Voice) ?? 0))
                .Concat(_loading.Where(loading => !loading.Key.IsPreview).Select(loading => (loading.Key.Id, loading.Value.Start)))
                .Where(playing => _session.Snapshot.TryGetSound(playing.Id, out var sound) && CanSilence(sound))
                .Select(playing => playing.Start),
        ];
        _poll.Wake();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task FinishAsync((SoundId Id, bool IsPreview) key, Task<SoundPlayResult> later)
    {
        var result = await later;

        // Only if it was not stopped or asked for again since.
        if (_loading.GetValueOrDefault(key).Later == later)
        {
            EndLoading(key);
        }

        Report(key, result);
        FollowVoices();
    }

    private void EndLoading((SoundId Id, bool IsPreview) key)
    {
        if (_loading.Remove(key))
        {
            LoadingChanged?.Invoke(this, key.Id);
        }
    }

    private void Report((SoundId Id, bool IsPreview) key, SoundPlayResult result)
    {
        var id = key.Id;
        var name = _session.Snapshot.TryGetSound(id, out var sound) ? sound.Name : Texts.Play_UnknownSound;
        (string? Text, string? ActionText, Action? Action) notice = result.Outcome switch
        {
            SoundPlayOutcome.LoadedTooLate => (Texts.Play_ReadyNow.With(name), Texts.Play_Play, key.IsPreview ? () => Preview(id) : () => Play(id)),
            SoundPlayOutcome.NotLoaded when WhyNotLoaded(name, result) is { } text => (text, null, null),
            SoundPlayOutcome.Refused when result.Refusal is PlayRefusal.NoOutput or PlayRefusal.EngineStopped =>
                (Texts.Play_NoDevice, Texts.Play_Devices, _chooseDevices),
            SoundPlayOutcome.Refused when result.Refusal == PlayRefusal.VoiceLimit => (Texts.Play_TooMany, null, null),
            SoundPlayOutcome.Refused => (Texts.Play_Empty.With(name), null, null),
            _ => default,
        };
        if (notice.Text is not null)
        {
            _notices.Show(notice.Text, notice.ActionText, notice.Action);
        }

        if (key.IsPreview)
        {
            Previewed?.Invoke(id, notice.Text);
        }
    }

    private static string? WhyNotLoaded(string name, SoundPlayResult result) => result.Message is { } message ? Texts.Play_FileProblem.With(name, message) : result.LoadOutcome switch
    {
        SoundLoadOutcome.Missing => Texts.Play_FileMissing.With(name),
        SoundLoadOutcome.Damaged => Texts.Play_FileDamaged.With(name),
        SoundLoadOutcome.Unsupported => Texts.Play_FileUnsupported.With(name),
        SoundLoadOutcome.TooLong => Texts.Play_FileTooLong.With(name),
        SoundLoadOutcome.FileError => Texts.Play_FileError.With(name),
        SoundLoadOutcome.TimedOut => Texts.Play_FileTimedOut.With(name),

        // It was removed, or the app is closing.
        _ => null,
    };
}
