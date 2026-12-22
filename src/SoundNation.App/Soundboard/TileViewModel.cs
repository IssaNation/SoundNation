using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;

namespace SoundNation.App.Soundboard;

/// <summary>
/// One sound on the soundboard. There is one per sound for as long as the library has it, whichever boards
/// show it, so what it knows about playing outlives the controls that come and go while scrolling.
/// </summary>
/// <remarks>
/// The frames of the poll end up here. <see cref="Follow"/> and <see cref="EndFrame"/> allocate nothing while
/// a sound goes on playing: progress has a plain event, not a bound property, which would box every value.
/// </remarks>
internal sealed partial class TileViewModel : ViewModelBase
{
    private MediaState _media;
    private bool _isLoading;

    // The voice that counts, as of the frame with this number.
    private long _frame;
    private VoiceInfo _voice;
    private bool _isFollowed;

    public TileViewModel(Sound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        Id = sound.Id;
        Sound = sound;
    }

    /// <summary>
    /// Raised when <see cref="Progress"/> changed.
    /// </summary>
    public event EventHandler? ProgressChanged;

    /// <summary>Gets the sound's ID.</summary>
    public SoundId Id { get; }

    /// <summary>Gets the sound as it is now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFavorite), nameof(Status))]
    public partial Sound Sound { get; private set; }

    /// <summary>Gets what the tile shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial TileState State { get; private set; }

    /// <summary>Gets or sets a value indicating whether the sound is being dragged.</summary>
    [ObservableProperty]
    public partial bool IsDragged { get; set; }

    /// <summary>Gets a value indicating whether the sound is one of the user's favorites.</summary>
    public bool IsFavorite => Sound.IsFavorite == true;

    /// <summary>Gets the sound's hotkey, which can be empty.</summary>
    public Chord Hotkey => Sound.Hotkey?.Chord ?? default;

    /// <summary>Gets how much of the sound has played, from 0 to 1.</summary>
    public double Progress { get; private set; }

    /// <summary>Gets a value indicating whether the sound plays or is paused.</summary>
    public bool IsActive => State is TileState.Playing or TileState.Listening or TileState.Paused;

    /// <summary>Gets a value indicating whether the sound's file cannot be played.</summary>
    public bool IsBroken => _media is MediaState.Missing or MediaState.Damaged or MediaState.Unsupported;

    private bool IsPreview => LibrarySoundPlayer.IsPreview(_voice.Tag);

    /// <summary>Gets the state in words, for a screen reader, or <see langword="null"/>.</summary>
    public string? Status
    {
        get
        {
            var state = State switch
            {
                TileState.Loading => Texts.Tile_Loading,
                TileState.Playing => Texts.Tile_Playing,
                TileState.Listening => Texts.Tile_Listening,
                TileState.Paused => Texts.Tile_Paused,
                TileState.Missing => Texts.Tile_Missing,
                TileState.Damaged => Texts.Tile_Damaged,
                TileState.Unsupported => Texts.Tile_Unsupported,
                _ => null,
            };
            return (state, IsFavorite) switch
            {
                (null, true) => Texts.Tile_Favorite,
                ({ } known, true) => Texts.Tile_StateAndFavorite.With(known),
                _ => state,
            };
        }
    }

    /// <summary>
    /// Takes over what the library says.
    /// </summary>
    /// <param name="sound">The sound.</param>
    /// <param name="media">The state of its file.</param>
    /// <param name="isLoading">Whether it is being loaded to play.</param>
    public void Update(Sound sound, MediaState media, bool isLoading)
    {
        Sound = sound;
        _media = media;
        _isLoading = isLoading;
        UpdateState();
    }

    /// <summary>
    /// Takes over whether the sound is being loaded to play.
    /// </summary>
    public void SetLoading(bool isLoading)
    {
        _isLoading = isLoading;
        UpdateState();
    }

    /// <summary>
    /// Takes one of the sound's voices from a frame. When there are several, the one that started last counts, and
    /// one that only the user tries out counts less than any other.
    /// </summary>
    /// <param name="voice">The voice.</param>
    /// <param name="frame">The number of the frame.</param>
    /// <returns>Whether the sound was not followed before. Then call <see cref="EndFrame"/> for it from now on.</returns>
    public bool Follow(in VoiceInfo voice, long frame)
    {
        var isPreview = LibrarySoundPlayer.IsPreview(voice.Tag);
        if (_frame != frame || (IsPreview == isPreview ? voice.Voice.Value > _voice.Voice.Value : IsPreview))
        {
            _frame = frame;
            _voice = voice;
        }

        var isNew = !_isFollowed;
        _isFollowed = true;
        return isNew;
    }

    /// <summary>
    /// Shows what the frame said.
    /// </summary>
    /// <param name="frame">The number of the frame.</param>
    /// <returns>Whether the sound still plays. If not, it is not followed any more.</returns>
    public bool EndFrame(long frame)
    {
        _isFollowed = _frame == frame;
        UpdateState();
        var progress = _isFollowed && _voice.Duration > TimeSpan.Zero ? Math.Clamp(_voice.Position / _voice.Duration, 0, 1) : 0;
        if (progress != Progress)
        {
            Progress = progress;
            ProgressChanged?.Invoke(this, EventArgs.Empty);
        }

        return _isFollowed;
    }

    // A sound that plays from memory while its file is gone still plays.
    private void UpdateState() => State =
        _isFollowed ? (IsPreview ? TileState.Listening : _voice.State == VoicePlayState.Paused ? TileState.Paused : TileState.Playing)
        : _isLoading ? TileState.Loading
        : _media switch
        {
            MediaState.Missing => TileState.Missing,
            MediaState.Damaged => TileState.Damaged,
            MediaState.Unsupported => TileState.Unsupported,
            _ => TileState.Ready,
        };
}
