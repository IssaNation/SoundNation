using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Hotkeys;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Library;

namespace SoundNation.App.Editor;

/// <summary>
/// What the user changes about one sound. Nothing reaches the library before <see cref="TrySave"/>, and then
/// only what the user changed, so that what happened to the sound meanwhile stays.
/// </summary>
internal sealed partial class SoundEditorViewModel : ViewModelBase, IDisposable
{
    /// <summary>The range of the volume slider in dB. The library can also hold lower volumes.</summary>
    public const double MinVolumeDb = -30;
    public const double MaxVolumeDb = PlaybackGain.MaxVolumeDb;

    /// <summary>The <see cref="PageIndex"/> of the tab with the hotkey and all about playing.</summary>
    public const int PlayingPage = 1;

    /// <summary>The <see cref="PageIndex"/> of the tab with the part that plays and its fades.</summary>
    public const int TrimPage = 2;

    private static readonly bool?[] NormalizeChoices = [null, true, false];

    private readonly AppServices _services;
    private readonly Sound _original;
    private readonly double _shownVolume;

    // The picture chosen here. The library deletes it again if no sound has it when this is disposed.
    private StoredImage? _stored;
    private CancellationTokenSource? _reading;

    public SoundEditorViewModel(AppServices services, Sound sound)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(sound);

        _services = services;
        _original = sound;
        Name = sound.Name;
        VolumeDb = _shownVolume = Math.Clamp(sound.VolumeDb, MinVolumeDb, MaxVolumeDb);
        NormalizeIndex = Array.IndexOf(NormalizeChoices, sound.Normalize);
        ColorIndex = sound.Color is null ? 0 : SoundPalette.Names.IndexOf(sound.Color) + 1;
        var play = sound.EffectivePlay;
        ModeIndex = (int)play.Mode;
        AudienceIndex = (int)play.Audience;
        Loop = play.Loop;
        StopOthers = play.StopOthers;
        MuteMicrophone = play.MuteMicrophone;
        Hotkey = new(services, sound.Id, isDraft: true);
        Trim = new(services, sound);
        Emoji = sound.Emoji ?? "";
        Image = sound.Image;
        Boards = [.. services.Session.Snapshot.Boards.Select(board => new EditorBoard(board, sound.Id))];
        FollowSettingText = $"As in the settings ({(services.Settings.Current.Sounds.EffectiveNormalize ? "on" : "off")})";
        NamePlaceholder = Path.GetFileNameWithoutExtension(sound.Media?.OriginalFileName) is { Length: > 0 } fileName ? fileName : "Sound";
        FileName = sound.Media?.OriginalFileName ?? "No file";
        FileDetails = DescribeFile(sound, services.Session.Library?.GetMediaState(sound.Id) ?? MediaState.Unknown);
        services.Hotkeys.Changed += OnHotkeysChanged;
        services.Playback.Changed += OnPlaybackChanged;
        services.Playback.LoadingChanged += OnLoadingChanged;
        services.Playback.Previewed += OnPreviewed;
        Hotkey.PropertyChanged += OnHotkeyPropertyChanged;
    }

    /// <summary>Gets or sets the tab: 0 for what the sound is, <see cref="PlayingPage"/> or <see cref="TrimPage"/>.</summary>
    [ObservableProperty]
    public partial int PageIndex { get; set; }

    /// <summary>Gets the sound's name as it was when the editor opened.</summary>
    public string OriginalName => _original.Name;

    /// <summary>Gets the pictures, for the preview.</summary>
    public SoundPictures Pictures => _services.Pictures;

    /// <summary>Gets the sound as it would be shown, for the preview.</summary>
    public Sound Preview => _original with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? NamePlaceholder : Name,
        Color = Color,
        Emoji = ValidEmoji,
        Image = Image,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial string? Name { get; set; }

    /// <summary>Gets the name the sound gets when the field is left empty.</summary>
    public string NamePlaceholder { get; }

    /// <summary>Gets or sets what the volume slider shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText))]
    public partial double VolumeDb { get; set; }

    public string VolumeText =>
        (IsVolumeChanged ? VolumeDb : _original.VolumeDb).ToString("+0.#;-0.#;0", CultureInfo.CurrentCulture) + " dB";

    /// <summary>Gets or sets the place in: as in the settings, on, off.</summary>
    [ObservableProperty]
    public partial int NormalizeIndex { get; set; }

    public string FollowSettingText { get; }

    /// <summary>Gets the hotkey, which is applied with everything else.</summary>
    public HotkeyBoxViewModel Hotkey { get; }

    /// <summary>Gets which part plays, with its fades.</summary>
    public TrimViewModel Trim { get; }

    /// <summary>Gets or sets what pressing the sound again does: a <see cref="PlayMode"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText), nameof(LoopHint))]
    public partial int ModeIndex { get; set; }

    /// <summary>Gets the chosen mode in a sentence.</summary>
    public string ModeText => (PlayMode)ModeIndex switch
    {
        PlayMode.Pause => "The next press pauses it, and the one after that goes on.",
        PlayMode.Restart => "Every press starts it from the beginning.",
        PlayMode.Overlap when _services.Settings.Current.Sounds.OneAtATime =>
            "Every press starts it again. It cannot play over itself while the settings allow only one sound at a time.",
        PlayMode.Overlap => "Every press plays it once more, on top of what plays already.",
        PlayMode.Hold when Hotkey.IsReserved =>
            "It plays only while you hold its hotkey. After a click on its tile, or in a game run as administrator, the next press stops it.",
        PlayMode.Hold => "It plays only while you hold its hotkey. A click on its tile starts it, and the next one stops it.",
        _ => "The next press stops it.",
    };

    /// <summary>Gets or sets who hears the sound: a <see cref="SoundAudience"/>.</summary>
    [ObservableProperty]
    public partial int AudienceIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoopHint))]
    public partial bool Loop { get; set; }

    /// <summary>Gets how a sound that repeats is stopped, where pressing it again does not do that.</summary>
    public string? LoopHint => Loop && (PlayMode)ModeIndex is PlayMode.Restart or PlayMode.Overlap ? "Pressing it again does not stop it. Stop all does." : null;

    [ObservableProperty]
    public partial bool StopOthers { get; set; }

    [ObservableProperty]
    public partial bool MuteMicrophone { get; set; }

    /// <summary>Gets a value indicating whether the user listens to the sound, or it is loaded for that.</summary>
    public bool IsListening => _services.Playback.IsPreviewing(_original.Id);

    public string ListenText => IsListening ? "Stop" : "Listen";

    /// <summary>Gets why the user hears nothing, or <see langword="null"/>. The app says it too, but behind the dialog.</summary>
    [ObservableProperty]
    public partial string? ListenProblem { get; private set; }

    /// <summary>Gets or sets the colour: 0 for automatic, then the names of <see cref="SoundPalette"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(ColorName))]
    public partial int ColorIndex { get; set; }

    /// <summary>Gets the name of the chosen colour. In a contrast theme all colours look the same.</summary>
    public string ColorName => ColorIndex <= 0 ? "Automatic" : NameOfColor(SoundPalette.Names[ColorIndex - 1]);

    /// <summary>
    /// Gets or sets the text of the emoji field. It is never corrected while the user types, because an emoji
    /// can arrive in several parts; more than one is refused with a sentence.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(EmojiProblem), nameof(LookNote))]
    public partial string? Emoji { get; set; }

    /// <summary>Gets what is wrong with the emoji, or <see langword="null"/>.</summary>
    public string? EmojiProblem => string.IsNullOrWhiteSpace(Emoji) || ValidEmoji is not null
        ? null
        : "Only one emoji fits here. Remove the rest.";

    /// <summary>Gets the picture the sound is to have.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(HasPicture), nameof(LookNote))]
    public partial SoundImage? Image { get; private set; }

    public bool HasPicture => Image is not null;

    /// <summary>Gets why the emoji is not in the preview, if it is not.</summary>
    public string? LookNote => HasPicture && ValidEmoji is not null ? "The picture is shown instead of the emoji." : null;

    /// <summary>Gets why the last picture could not be used, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? PictureProblem { get; set; }

    /// <summary>Gets a value indicating whether a picture is being read.</summary>
    [ObservableProperty]
    public partial bool IsReadingPicture { get; private set; }

    public IReadOnlyList<EditorBoard> Boards { get; }

    public bool HasBoards => Boards.Count > 0;

    public string FileName { get; }

    public string FileDetails { get; }

    /// <summary>Gets why the changes could not be saved, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    private bool IsVolumeChanged => VolumeDb != _shownVolume;

    private bool? Normalize => NormalizeIndex >= 0 ? NormalizeChoices[NormalizeIndex] : _original.Normalize;

    // A name from a newer build counts as automatic, but stays unless the user chooses something.
    private bool IsColorChanged => ColorIndex != (_original.Color is null ? 0 : SoundPalette.Names.IndexOf(_original.Color) + 1);

    private string? Color => !IsColorChanged ? _original.Color : ColorIndex <= 0 ? null : SoundPalette.Names[ColorIndex - 1];

    private string? ValidEmoji => OneCharacterOf(Emoji);

    /// <summary>
    /// Gets a text's only character as people count them, such as an emoji of many code points.
    /// </summary>
    /// <returns>The character, or <see langword="null"/> if there is none, more than one, or nothing to see.</returns>
    internal static string? OneCharacterOf(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0 || StringInfo.GetNextTextElementLength(trimmed) != trimmed.Length || !Rune.TryGetRuneAt(trimmed, 0, out var first))
        {
            return null;
        }

        return Rune.GetUnicodeCategory(first) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark ? null : trimmed;
    }

    /// <summary>
    /// Reads a picture and shows it in the preview. A newer call takes the place of one that still reads.
    /// </summary>
    /// <param name="open">Opens the picture's file. Called on the thread pool.</param>
    public Task UsePictureAsync(Func<Task<Stream>> open) => UsePictureAsync(Task.FromResult(open));

    /// <summary>
    /// The same for a picture that still has to be found, for example on a slow clipboard. Until then nothing can be saved.
    /// </summary>
    /// <param name="finding">Finds what opens the picture, or fails with a <see cref="PictureException"/>.</param>
    public async Task UsePictureAsync(Task<Func<Task<Stream>>> finding)
    {
        CancelReading();
        PictureProblem = null;
        if (_services.Session.EditObstacle is { } obstacle)
        {
            PictureProblem = obstacle;
            return;
        }

        var images = _services.Session.Library!.Images;
        var reading = _reading = new();
        IsReadingPicture = true;
        try
        {
            var open = await finding.WaitAsync(reading.Token);
            var png = await PictureMaker.MakeAsync(open, reading.Token);
            var stored = await images.StoreAsync(png, reading.Token);
            if (reading != _reading)
            {
                stored.Dispose();
                return;
            }

            var before = _stored;
            _stored = stored;
            Image = stored.Image;
            before?.Dispose();
        }
        catch (OperationCanceledException)
        {
            // Another picture was chosen, or the editor was closed.
        }
        catch (Exception exception) when (exception is PictureException or IOException or UnauthorizedAccessException)
        {
            if (reading == _reading)
            {
                PictureProblem = exception is PictureException ? exception.Message : "The picture could not be saved with your sounds.";
            }
        }
        finally
        {
            if (reading == _reading)
            {
                _reading = null;
                IsReadingPicture = false;
            }

            reading.Dispose();
        }
    }

    /// <summary>
    /// Takes the picture away.
    /// </summary>
    public void RemovePicture()
    {
        CancelReading();
        PictureProblem = null;
        Image = null;
    }

    /// <summary>
    /// Finds out whether the changes can be saved now. If not, this, the emoji or the trim has a problem to show.
    /// </summary>
    public bool CanSave()
    {
        Problem = _services.Session.EditObstacle
            ?? (!_services.Session.Snapshot.TryGetSound(_original.Id, out _) ? "This sound was deleted meanwhile, so the changes cannot be saved."
                : IsReadingPicture ? "The picture is still being read. Try again in a moment."
                : null);
        return Trim.CheckTimes() && Problem is null && EmojiProblem is null;
    }

    /// <summary>
    /// Saves what the user changed.
    /// </summary>
    /// <returns>Whether that was possible. If not, the changes are still here, and <see cref="Problem"/>,
    /// <see cref="EmojiProblem"/> or <see cref="TrimViewModel.Problem"/> says why.</returns>
    public bool TrySave()
    {
        if (!CanSave())
        {
            return false;
        }

        try
        {
            if (_services.Session.TryEdit(Save) && Hotkey.Save())
            {
                return true;
            }
        }
        catch (LibraryReadOnlyException)
        {
            // Said below.
        }

        Problem = _services.Session.EditObstacle ?? "Your sounds cannot be changed now.";
        return false;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _services.Hotkeys.Changed -= OnHotkeysChanged;
        _services.Playback.Changed -= OnPlaybackChanged;
        _services.Playback.LoadingChanged -= OnLoadingChanged;
        _services.Playback.Previewed -= OnPreviewed;
        Hotkey.PropertyChanged -= OnHotkeyPropertyChanged;
        Hotkey.EndCapture();
        if (IsListening)
        {
            _services.Playback.StopPreview(_original.Id);
        }

        Trim.Dispose();

        CancelReading();
        _stored?.Dispose();
        _stored = null;
    }

    /// <summary>Gets a colour of <see cref="SoundPalette"/> as a word to show.</summary>
    internal static string NameOfColor(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    private static string DescribeFile(Sound sound, MediaState state)
    {
        var details = new List<string>();
        if (state is MediaState.Missing or MediaState.Damaged or MediaState.Unsupported)
        {
            details.Add(state switch
            {
                MediaState.Missing => "the file is missing",
                MediaState.Damaged => "the file is damaged",
                _ => "this PC cannot play it",
            });
        }

        if (sound.Analysis is { } analysis)
        {
            details.Add(analysis.SourceFormat ?? "Sound");
            details.Add(analysis.Duration.TotalMinutes >= 1
                ? analysis.Duration.ToString(analysis.Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.CurrentCulture)
                : $"{analysis.Duration.TotalSeconds:0.0} s");
            details.Add($"{analysis.SourceSampleRate / 1000.0:0.#} kHz");
            details.Add(analysis.SourceChannels switch { 1 => "mono", 2 => "stereo", var channels => $"{channels} channels" });
        }

        if (sound.Media is { } media)
        {
            details.Add(media.ByteLength >= 1024 * 1024 ? $"{media.ByteLength / 1024.0 / 1024:0.0} MB" : $"{Math.Max(1, media.ByteLength / 1024)} KB");
        }

        if (sound.AddedUtc is { } added)
        {
            details.Add($"added {added.ToLocalTime():d}");
        }

        var text = string.Join(", ", details);
        return text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
    }

    private void Save(SoundLibrary library)
    {
        var id = _original.Id;
        if (Name != _original.Name)
        {
            library.RenameSound(id, Name);
        }

        if (IsVolumeChanged)
        {
            library.SetSoundVolume(id, VolumeDb);
        }

        if (Normalize != _original.Normalize)
        {
            library.SetSoundNormalize(id, Normalize);
        }

        if (Trim.IsChanged)
        {
            library.SetSoundTrim(id, Trim.Result);
        }

        if (library.Snapshot.TryGetSound(id, out var current))
        {
            library.SetSoundPlay(id, Changed(_original.EffectivePlay, current.EffectivePlay));
        }

        // The look is written as a whole, so what was not changed here comes from the library as it is now.
        var isEmojiChanged = (Emoji ?? "") != (_original.Emoji ?? "");
        var isImageChanged = Image != _original.Image;
        if ((IsColorChanged || isEmojiChanged || isImageChanged) && library.Snapshot.TryGetSound(id, out var now))
        {
            library.SetSoundLook(id, IsColorChanged ? Color : now.Color, isEmojiChanged ? ValidEmoji : now.Emoji, isImageChanged ? Image : now.Image);
        }

        var gone = new List<string>();
        foreach (var board in Boards.Where(board => board.IsChanged))
        {
            if (board.IsOn && !library.AddToBoard(board.Id, id))
            {
                gone.Add(board.Name);
            }
            else if (!board.IsOn)
            {
                library.RemoveFromBoard(board.Id, id);
            }
        }

        if (gone.Count > 0)
        {
            _services.Notices.Show($"Saved, but not on {string.Join(", ", gone)}, which was deleted meanwhile.");
        }
    }

    // How the sound plays now, with what was chosen here.
    private SoundPlaySettings Changed(SoundPlaySettings before, SoundPlaySettings now) => now with
    {
        Mode = ModeIndex >= 0 && ModeIndex != (int)before.Mode ? (PlayMode)ModeIndex : now.Mode,
        Audience = AudienceIndex >= 0 && AudienceIndex != (int)before.Audience ? (SoundAudience)AudienceIndex : now.Audience,
        Loop = Loop != before.Loop ? Loop : now.Loop,
        StopOthers = StopOthers != before.StopOthers ? StopOthers : now.StopOthers,
        MuteMicrophone = MuteMicrophone != before.MuteMicrophone ? MuteMicrophone : now.MuteMicrophone,
    };

    /// <summary>
    /// Plays the sound for the user alone with the volume, loudness and trim as chosen now, or stops that again.
    /// </summary>
    [RelayCommand]
    private void Listen()
    {
        var trim = Trim.Result;
        if (!IsListening)
        {
            Trim.Follow(trim);
        }

        _services.Playback.Preview(
            _original.Id,
            _original with { VolumeDb = IsVolumeChanged ? VolumeDb : _original.VolumeDb, Normalize = Normalize, Trim = trim });
    }

    partial void OnPageIndexChanged(int value) => Trim.Show(value == TrimPage);

    private void OnHotkeysChanged(object? sender, EventArgs e) => Hotkey.Refresh();

    // It says whether the hotkey is kept from other programs.
    private void OnHotkeyPropertyChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(ModeText));

    private void OnPlaybackChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(ListenText));

    private void OnLoadingChanged(object? sender, SoundId id) => OnPropertyChanged(nameof(ListenText));

    private void OnPreviewed(SoundId id, string? problem)
    {
        if (id == _original.Id)
        {
            ListenProblem = problem;
        }
    }

    private void CancelReading()
    {
        var reading = _reading;
        _reading = null;
        IsReadingPicture = false;
        reading?.Cancel();
    }
}
