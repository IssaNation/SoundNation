using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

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

    // The request that counts for each sound that is being loaded to play.
    private readonly Dictionary<SoundId, Request> _loading = [];

    // The voices that only try a sound out. What a press does goes by the others.
    private readonly HashSet<VoiceId> _previews = [];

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
    /// Raised after <see cref="IsLoading"/> changed for a sound.
    /// </summary>
    public event EventHandler<SoundId>? LoadingChanged;

    /// <summary>
    /// Raised after a sound started, ended, was paused or went on, also while the window is hidden.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets whether a sound was asked for and is still being loaded. It starts by itself if that is quick.
    /// </summary>
    public bool IsLoading(SoundId id) => _loading.ContainsKey(id);

    /// <summary>
    /// Gets whether a sound plays, is paused or is about to start, other than to try it out.
    /// </summary>
    public bool IsPlaying(SoundId id) =>
        (_loading.TryGetValue(id, out var request) && !request.IsPreview) || Voices(id).Any(voice => !_previews.Contains(voice.Voice));

    /// <summary>
    /// Gets whether a sound plays for the user alone, to try it out.
    /// </summary>
    public bool IsPreviewing(SoundId id) =>
        _loading.TryGetValue(id, out var request) ? request.IsPreview : Voices(id).Any(voice => _previews.Contains(voice.Voice));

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

        var mode = sound.EffectivePlay.Mode;
        if (mode == PlayMode.Hold && isHeld)
        {
            _held.Add(id);
            Start(sound, SoundStops.Itself);
            return;
        }

        var isLoading = _loading.TryGetValue(id, out var request) && !request.IsPreview;
        var voices = Voices(id).Where(voice => !_previews.Contains(voice.Voice)).ToList();
        if (mode is PlayMode.Restart or PlayMode.Overlap || (voices.Count == 0 && !isLoading))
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
    /// <param name="likeThis">The sound with another volume or loudness choice, to try them before they are saved.</param>
    public void Preview(SoundId id, Sound? likeThis = null)
    {
        if (_session.Player is not { } player)
        {
            return;
        }

        if (!IsPreviewing(id))
        {
            Follow(id, player.Play(id, AudioOutputs.Me, likeThis: likeThis), isPreview: true);
        }
        else if (IsLoading(id))
        {
            Stop(id);
        }
        else
        {
            foreach (var voice in Voices(id).Where(voice => _previews.Contains(voice.Voice)))
            {
                _engine.StopSound(voice.Voice);
            }

            FollowVoices();
        }
    }

    /// <summary>
    /// Stops a sound with a short fade, and does not start it if it is still being loaded.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void Stop(SoundId id)
    {
        _session.Player?.Stop(id);
        EndLoading(id);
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

        foreach (var id in _loading.Keys.ToList())
        {
            EndLoading(id);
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
        var result = player.Play(sound.Id, outputs, play.Loop, stops: stops);
        if (stops.HasFlag(SoundStops.Others))
        {
            // The player does not start these any more.
            foreach (var other in _loading.Keys.Where(other => other != sound.Id).ToList())
            {
                EndLoading(other);
            }
        }

        Follow(sound.Id, result, isPreview: false);
    }

    private void Follow(SoundId id, SoundPlayResult result, bool isPreview)
    {
        if (result.Later is { } later)
        {
            var request = new Request(isPreview);
            _loading[id] = request;
            LoadingChanged?.Invoke(this, id);
            _ = FinishAsync(id, later, request);
        }
        else
        {
            // Asking again took a request back that was still loading.
            EndLoading(id);
            Report(id, result, isPreview);
        }
    }

    // What follows from which sounds play now.
    private void FollowVoices()
    {
        Span<VoiceInfo> voices = stackalloc VoiceInfo[LivePoll.MaxVoices];
        voices = voices[.._engine.GetVoices(voices)];
        var isSilencing = false;
        var previews = _previews.Count == 0 ? null : new HashSet<VoiceId>();
        foreach (var voice in voices)
        {
            if (_previews.Contains(voice.Voice))
            {
                previews!.Add(voice.Voice);
            }

            isSilencing |= voice.State == VoicePlayState.Playing
                && voice.PlayingOn.HasFlag(AudioOutputs.Others)
                && TryGetSound(voice.Tag, out var id)
                && _session.Snapshot.TryGetSound(id, out var sound)
                && sound.EffectivePlay.MuteMicrophone;
        }

        if (previews is not null)
        {
            _previews.IntersectWith(previews);
        }

        _audio.SilencedBySound = isSilencing;
        _poll.Wake();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task FinishAsync(SoundId id, Task<SoundPlayResult> later, Request request)
    {
        var result = await later;

        // Only if it was not stopped or asked for again since.
        if (_loading.GetValueOrDefault(id) == request)
        {
            EndLoading(id);
        }

        Report(id, result, request.IsPreview);
    }

    private void EndLoading(SoundId id)
    {
        if (_loading.Remove(id))
        {
            LoadingChanged?.Invoke(this, id);
        }
    }

    private void Report(SoundId id, SoundPlayResult result, bool isPreview)
    {
        var name = _session.Snapshot.TryGetSound(id, out var sound) ? sound.Name : "The sound";
        switch (result.Outcome)
        {
            case SoundPlayOutcome.Started:
                if (isPreview)
                {
                    _previews.Add(result.Voice);
                }

                FollowVoices();
                break;
            case SoundPlayOutcome.LoadedTooLate:
                _notices.Show($"{name} is ready now.", "Play", isPreview ? () => Preview(id) : () => Play(id));
                break;
            case SoundPlayOutcome.NotLoaded when WhyNotLoaded(result) is { } reason:
                _notices.Show($"{name}: {reason}");
                break;
            case SoundPlayOutcome.Refused when result.Refusal is PlayRefusal.NoOutput or PlayRefusal.EngineStopped:
                _notices.Show("No sound can play, because no device for it is in use.", "Devices", _chooseDevices);
                break;
            case SoundPlayOutcome.Refused when result.Refusal == PlayRefusal.VoiceLimit:
                _notices.Show("Too many sounds play at once.");
                break;
            case SoundPlayOutcome.Refused:
                _notices.Show($"{name} has no sound in it.");
                break;
        }
    }

    private static string? WhyNotLoaded(SoundPlayResult result) => result.Message ?? result.LoadOutcome switch
    {
        SoundLoadOutcome.Missing => "its file is missing.",
        SoundLoadOutcome.Damaged => "its file is damaged.",
        SoundLoadOutcome.Unsupported => "this PC cannot play its format.",
        SoundLoadOutcome.TooLong => "it is too long.",
        SoundLoadOutcome.FileError => "its file could not be read just now.",
        SoundLoadOutcome.TimedOut => "loading its file took too long.",

        // It was removed, or the app is closing.
        _ => null,
    };

    // Compared by reference: each request is one of its own.
    private sealed class Request(bool isPreview)
    {
        public bool IsPreview => isPreview;
    }
}
