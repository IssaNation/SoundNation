using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Core.Library;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The home page: the user's sounds, and the player bar under them.
/// </summary>
internal sealed partial class SoundboardPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public SoundboardPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        PlayerBar = new(services);
    }

    /// <summary>Gets the player bar, which has a view model and a view of its own.</summary>
    public PlayerBarViewModel PlayerBar { get; }

    /// <summary>Gets the pictures of the sounds.</summary>
    public SoundPictures Pictures => _services.Pictures;

    /// <summary>Gets the sounds to show.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Sound> Sounds { get; private set; } = [];

    /// <summary>Gets what there is to say instead of sounds, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    public override void OnNavigatedTo()
    {
        _services.Session.StateChanged += OnSessionChanged;
        _services.Session.LibraryChanged += OnSessionChanged;
        Refresh();
        PlayerBar.OnNavigatedTo();
    }

    public override void OnNavigatedFrom()
    {
        _services.Session.StateChanged -= OnSessionChanged;
        _services.Session.LibraryChanged -= OnSessionChanged;
        PlayerBar.OnNavigatedFrom();
    }

    private void OnSessionChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var session = _services.Session;
        Sounds = session.Snapshot.Sounds;
        Message = session.State switch
        {
            SessionState.Opening => "Opening your sounds...",
            SessionState.Failed => session.Failure,
            _ when Sounds.Count == 0 => "There are no sounds yet.",
            _ => null,
        };
    }

    // Plays it, or stops it if it plays.
    [RelayCommand]
    private void Play(Sound sound) => _services.Playback.Toggle(sound.Id);
}
