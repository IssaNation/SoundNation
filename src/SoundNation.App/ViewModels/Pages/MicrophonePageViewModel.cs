using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The microphone: on or off, mute, level, and what its state is in words.
/// </summary>
internal sealed partial class MicrophonePageViewModel : PageViewModel
{
    private readonly AppServices _services;
    private IDisposable? _poll;

    public MicrophonePageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets or sets a value indicating whether the microphone is used. Off closes its device.</summary>
    public bool IsOn
    {
        get => _services.Audio.IsMicrophoneOn;
        set => _services.Audio.SetMicrophoneOn(value);
    }

    /// <summary>Gets or sets a value indicating whether the microphone is muted.</summary>
    public bool IsMuted
    {
        get => _services.Audio.Microphone.Muted;
        set => _services.Audio.SetMuted(EngineChannel.Microphone, value);
    }

    /// <summary>Gets or sets the level.</summary>
    public double Level
    {
        get => _services.Audio.Microphone.Level;
        set => _services.Audio.SetLevel(EngineChannel.Microphone, value);
    }

    /// <summary>Gets the peak of the microphone, before its level and mute.</summary>
    [ObservableProperty]
    public partial double Peak { get; private set; }

    /// <summary>Gets the state of the device in words.</summary>
    [ObservableProperty]
    public partial EndpointAdvice? Status { get; private set; }

    public override void OnNavigatedTo()
    {
        _services.Audio.Changed += OnChanged;
        _services.Audio.StatusChanged += OnChanged;
        _services.Settings.Changed += OnChanged;
        _poll = _services.Poll.Register(frame => Peak = frame.Microphone);
        OnChanged(this, EventArgs.Empty);
    }

    public override void OnNavigatedFrom()
    {
        _services.Audio.Changed -= OnChanged;
        _services.Audio.StatusChanged -= OnChanged;
        _services.Settings.Changed -= OnChanged;
        _poll?.Dispose();
        _poll = null;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(Level));
        Status = _services.Audio.GetAdvice(EndpointRole.Microphone);
    }

    [RelayCommand]
    private void Act() => _services.Do(EndpointRole.Microphone, Status?.Action ?? EndpointAction.None);
}
