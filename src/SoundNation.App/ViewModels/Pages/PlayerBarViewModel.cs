using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The bar at the bottom of the soundboard: what plays, and how loud the sounds are for the user and for others.
/// </summary>
internal sealed partial class PlayerBarViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private IDisposable? _poll;
    private long _tag;

    public PlayerBarViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets the name of the sound that started last, or <see langword="null"/> while nothing plays.</summary>
    [ObservableProperty]
    public partial string? NowPlaying { get; private set; }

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
        _poll = _services.Poll.Register(OnFrame);
        OnAudioChanged(this, EventArgs.Empty);
    }

    /// <summary>
    /// Called when the page with the bar is left.
    /// </summary>
    public void OnNavigatedFrom()
    {
        _services.Audio.Changed -= OnAudioChanged;
        _poll?.Dispose();
        _poll = null;
    }

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(MeLevel));
        OnPropertyChanged(nameof(OthersLevel));
    }

    private void OnFrame(LiveFrame frame)
    {
        MePeak = frame.Me;
        OthersPeak = frame.Others;

        // A voice's number grows with each one that starts.
        VoiceInfo newest = default;
        foreach (var voice in frame.Voices)
        {
            if (voice.State != VoicePlayState.Ending && voice.Voice.Value > newest.Voice.Value)
            {
                newest = voice;
            }
        }

        if (newest.Voice.Value == 0)
        {
            NowPlaying = null;
        }
        else if (NowPlaying is null || newest.Tag != _tag)
        {
            _tag = newest.Tag;
            NowPlaying = _services.Playback.TryGetSound(newest.Tag, out var id) && _services.Session.Snapshot.TryGetSound(id, out var sound)
                ? sound.Name
                : "A sound";
        }
    }

    [RelayCommand]
    private void StopAll() => _services.Playback.StopAll();
}
