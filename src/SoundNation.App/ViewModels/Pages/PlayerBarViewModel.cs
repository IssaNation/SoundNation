using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The bar at the bottom of the soundboard: what plays, and how loud the sounds are for the user and for others.
/// </summary>
/// <remarks>
/// A frame of the poll allocates nothing here unless something changed that is shown in words, which the time
/// does once a second.
/// </remarks>
internal sealed partial class PlayerBarViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private IDisposable? _poll;

    // What the bar shows now, to see in the next frame what changed.
    private VoiceInfo _newest;
    private int _others;
    private long _elapsedSeconds = -1;
    private bool _isNoteStale;

    public PlayerBarViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>
    /// Raised when <see cref="Progress"/> changed, up to 30 times a second. An event of its own, because a
    /// binding would allocate each time.
    /// </summary>
    public event Action? ProgressChanged;

    /// <summary>Gets the name of the sound that started last, or <see langword="null"/> while nothing plays.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaying))]
    [NotifyCanExecuteChangedFor(nameof(PauseOrResumeCommand))]
    public partial string? NowPlaying { get; private set; }

    /// <summary>Gets a value indicating whether a sound plays or is paused.</summary>
    public bool IsPlaying => NowPlaying is not null;

    /// <summary>Gets the sound that started last, for its look. <see langword="null"/> also if it was deleted since.</summary>
    [ObservableProperty]
    public partial Sound? Sound { get; private set; }

    /// <summary>Gets the pictures of the sounds.</summary>
    public SoundPictures Pictures => _services.Pictures;

    /// <summary>Gets a value indicating whether that sound is paused.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(PauseText))]
    public partial bool IsPaused { get; private set; }

    /// <summary>Gets a value indicating whether the user only tries that sound out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial bool IsPreview { get; private set; }

    public string StateText => IsPaused ? "Paused" : IsPreview ? "Only for you" : "Now playing";

    /// <summary>Gets what the pause button does.</summary>
    public string PauseText => IsPaused ? "Resume" : "Pause";

    /// <summary>Gets how many more sounds play, such as "+2 more", or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? MoreText { get; private set; }

    /// <summary>Gets the time since the start and the length, such as "0:02 / 0:05".</summary>
    [ObservableProperty]
    public partial string? TimeText { get; private set; }

    /// <summary>Gets who does not hear the sound although a device for them is chosen, or <see langword="null"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShortNote))]
    public partial string? Note { get; private set; }

    /// <summary>Gets <see cref="Note"/> without the reason, for a narrow window. The status strip names the device too.</summary>
    public string? ShortNote => Note?.Split(':')[0].TrimEnd('.');

    /// <summary>Gets how far the sound is, from 0 to 1.</summary>
    public double Progress { get; private set; }

    /// <summary>Gets the peak of all the user hears, the microphone included.</summary>
    [ObservableProperty]
    public partial double MePeak { get; private set; }

    /// <summary>Gets the peak of all that others hear, the microphone included.</summary>
    [ObservableProperty]
    public partial double OthersPeak { get; private set; }

    /// <summary>Gets or sets how loud the user hears the sounds.</summary>
    public double MeLevel
    {
        get => _services.Audio.Sounds.Me;
        set => _services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, value);
    }

    /// <summary>Gets or sets how loud others hear the sounds.</summary>
    public double OthersLevel
    {
        get => _services.Audio.Sounds.Others;
        set => _services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, value);
    }

    /// <summary>
    /// Called when the page with the bar is shown.
    /// </summary>
    public void OnNavigatedTo()
    {
        _services.Audio.Changed += OnAudioChanged;
        _services.Audio.StatusChanged += OnStatusChanged;
        _services.Session.LibraryChanged += OnLibraryChanged;
        _poll = _services.Poll.Register(OnFrame);
        OnAudioChanged(this, EventArgs.Empty);
        ShowSound();
        _isNoteStale = true;
    }

    /// <summary>
    /// Called when the page with the bar is left.
    /// </summary>
    public void OnNavigatedFrom()
    {
        _services.Audio.Changed -= OnAudioChanged;
        _services.Audio.StatusChanged -= OnStatusChanged;
        _services.Session.LibraryChanged -= OnLibraryChanged;
        _poll?.Dispose();
        _poll = null;
    }

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(MeLevel));
        OnPropertyChanged(nameof(OthersLevel));
    }

    private void OnStatusChanged(object? sender, EventArgs e)
    {
        // A paused sound may get no frame by itself.
        _isNoteStale = true;
        _services.Poll.Wake();
    }

    // The sound may have a new name or look, or be gone.
    private void OnLibraryChanged(object? sender, EventArgs e) => ShowSound();

    internal void OnFrame(LiveFrame frame)
    {
        MePeak = frame.Me;
        OthersPeak = frame.Others;

        // A voice's number grows with each one that starts.
        VoiceInfo newest = default;
        var count = 0;
        foreach (var voice in frame.Voices)
        {
            if (voice.State != VoicePlayState.Ending)
            {
                count++;
                newest = voice.Voice.Value > newest.Voice.Value ? voice : newest;
            }
        }

        var before = _newest;
        _newest = newest;
        if (newest.Voice != before.Voice)
        {
            ShowSound();
        }

        if (Math.Max(0, count - 1) is var others && others != _others)
        {
            _others = others;
            MoreText = others == 0 ? null : string.Create(CultureInfo.CurrentCulture, $"+{others} more");
        }

        IsPaused = newest.State == VoicePlayState.Paused;
        IsPreview = LibrarySoundPlayer.IsPreview(newest.Tag);
        ShowTime(newest.Voice != before.Voice || newest.Duration != before.Duration);
        if (_isNoteStale || newest.Voice != before.Voice || newest.PlayingOn != before.PlayingOn)
        {
            _isNoteStale = false;
            Note = newest.Voice.Value == 0 ? null : DescribeOutputs(newest.PlayingOn, isSameVoice: newest.Voice == before.Voice);
        }
    }

    private void ShowSound()
    {
        if (_newest.Voice.Value == 0)
        {
            Sound = null;
            NowPlaying = null;
            return;
        }

        Sound = _services.Playback.TryGetSound(_newest.Tag, out var id) && _services.Session.Snapshot.TryGetSound(id, out var sound) ? sound : null;
        NowPlaying = Sound?.Name ?? "A sound";
    }

    private void ShowTime(bool isOther)
    {
        var duration = _newest.Duration;
        var progress = duration > TimeSpan.Zero ? Math.Clamp(_newest.Position / duration, 0, 1) : 0;
        if (progress != Progress)
        {
            Progress = progress;
            ProgressChanged?.Invoke();
        }

        var elapsed = _newest.Voice.Value == 0 ? -1 : (long)_newest.Position.TotalSeconds;
        if (elapsed != _elapsedSeconds || isOther)
        {
            _elapsedSeconds = elapsed;
            TimeText = elapsed < 0 ? null : $"{Format(elapsed)} / {Format(Math.Max(1, (long)Math.Round(duration.TotalSeconds)))}";
        }
    }

    private static string Format(long seconds) => seconds >= 3600
        ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");

    // Only a device the user has chosen can be missing: without one, playing on the other is as it should be.
    private string? DescribeOutputs(AudioOutputs playingOn, bool isSameVoice)
    {
        var isForMe = playingOn.HasFlag(AudioOutputs.Me);
        if (isForMe == playingOn.HasFlag(AudioOutputs.Others))
        {
            return null;
        }

        var status = _services.Audio.GetStatus(isForMe ? EndpointRole.Others : EndpointRole.Me);
        if (status.Problem == EndpointProblem.NotSelected)
        {
            return null;
        }

        var hearing = isForMe ? "Only you hear this" : "Only others hear this";
        var name = status.DeviceName ?? "the other device";
        return status switch
        {
            // At its end a sound leaves one output a moment before the other, which is nothing to tell.
            { State: EndpointState.Running } when isSameVoice => Note is null ? null : $"{hearing} one.",
            { State: EndpointState.Running } => $"{hearing} one.",
            { Problem: EndpointProblem.NotFound or EndpointProblem.NotPresent or EndpointProblem.Lost } => $"{hearing}: {name} is not connected.",
            _ => $"{hearing}: {name} cannot be used now.",
        };
    }

    [RelayCommand(CanExecute = nameof(IsPlaying))]
    private void PauseOrResume()
    {
        if (IsPaused)
        {
            _services.Playback.Resume(_newest.Voice);
        }
        else
        {
            _services.Playback.Pause(_newest.Voice);
        }
    }

    [RelayCommand]
    private void StopAll() => _services.Playback.StopAll();
}
