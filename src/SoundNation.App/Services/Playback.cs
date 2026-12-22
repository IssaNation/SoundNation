using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.App.Services;

/// <summary>
/// The commands that play and stop sounds. They wake the poll, and say in a notice why a sound did not play.
/// </summary>
/// <remarks>On the UI thread only. None of them waits. Before the library is open they do nothing.</remarks>
internal sealed class Playback
{
    private readonly SoundSession _session;
    private readonly IAudioEngine _engine;
    private readonly LivePoll _poll;
    private readonly Notices _notices;
    private readonly Action _chooseDevices;

    // The request that counts for each sound that is being loaded to play.
    private readonly Dictionary<SoundId, Task<SoundPlayResult>> _loading = [];

    /// <param name="session">The library and its player.</param>
    /// <param name="engine">The engine.</param>
    /// <param name="poll">Woken when something starts.</param>
    /// <param name="notices">Told why a sound did not play.</param>
    /// <param name="chooseDevices">Shows the page where devices are chosen.</param>
    public Playback(SoundSession session, IAudioEngine engine, LivePoll poll, Notices notices, Action chooseDevices)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(chooseDevices);

        _session = session;
        _engine = engine;
        _poll = poll;
        _notices = notices;
        _chooseDevices = chooseDevices;
    }

    /// <summary>
    /// Raised after <see cref="IsLoading"/> changed for a sound.
    /// </summary>
    public event EventHandler<SoundId>? LoadingChanged;

    /// <summary>
    /// Gets whether a sound was asked for and is still being loaded. It starts by itself if that is quick.
    /// </summary>
    public bool IsLoading(SoundId id) => _loading.ContainsKey(id);

    /// <summary>
    /// Plays a sound, or stops it if it plays, is paused or is about to start.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void Toggle(SoundId id)
    {
        if (_session.Player is not { } player)
        {
            return;
        }

        if (IsLoading(id) || player.GetVoices(id).Any(voice => voice.State != VoicePlayState.Ending))
        {
            Stop(id);
        }
        else
        {
            Play(id);
        }
    }

    /// <summary>
    /// Plays a sound, also when it plays already.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="outputs">Who hears it.</param>
    public void Play(SoundId id, AudioOutputs outputs = AudioOutputs.Both)
    {
        if (_session.Player is not { } player)
        {
            return;
        }

        var result = player.Play(id, outputs);
        if (result.Later is { } later)
        {
            _loading[id] = later;
            LoadingChanged?.Invoke(this, id);
            _ = FinishAsync(id, later);
        }
        else
        {
            // Asking again took a request back that was still loading.
            EndLoading(id);
            Report(id, result);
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
        _poll.Wake();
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

        _poll.Wake();
    }

    /// <summary>Pauses one voice; see <see cref="LiveFrame.Voices"/>.</summary>
    /// <param name="voice">The voice.</param>
    public void Pause(VoiceId voice)
    {
        _engine.PauseSound(voice);
        _poll.Wake();
    }

    /// <summary>Goes on with a paused voice.</summary>
    /// <param name="voice">The voice.</param>
    public void Resume(VoiceId voice)
    {
        _engine.ResumeSound(voice);
        _poll.Wake();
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

    private async Task FinishAsync(SoundId id, Task<SoundPlayResult> later)
    {
        var result = await later;

        // Only if it was not stopped or asked for again since.
        if (_loading.GetValueOrDefault(id) == later)
        {
            EndLoading(id);
        }

        Report(id, result);
    }

    private void EndLoading(SoundId id)
    {
        if (_loading.Remove(id))
        {
            LoadingChanged?.Invoke(this, id);
        }
    }

    private void Report(SoundId id, SoundPlayResult result)
    {
        var name = _session.Snapshot.TryGetSound(id, out var sound) ? sound.Name : "The sound";
        switch (result.Outcome)
        {
            case SoundPlayOutcome.Started:
                _poll.Wake();
                break;
            case SoundPlayOutcome.LoadedTooLate:
                _notices.Show($"{name} is ready now.", "Play", () => Play(id));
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
}
