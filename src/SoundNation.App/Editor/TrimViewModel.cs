using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.App.Editor;

/// <summary>
/// Which part of a sound plays, and its fades, while the user changes them. Times are in seconds from the start of the file.
/// </summary>
/// <remarks>The sound is loaded when the tab is first shown. Until then, and if that fails, nothing changes.</remarks>
internal sealed partial class TrimViewModel : ViewModelBase, IDisposable
{
    /// <summary>The shortest part that can be chosen, in seconds. A sound that is shorter plays as a whole.</summary>
    public const double MinPart = 0.05;

    // Enough for the width of the dialog on a screen with large scaling.
    private const int Columns = 1000;

    // What is left around the audible part, in seconds. The end of a sound fades below what counts as audible.
    private const double RoomBefore = 0.01;
    private const double RoomAfter = 0.05;

    private readonly AppServices _services;
    private readonly Sound _original;
    private readonly TimeField[] _fields;

    // Kept so that the sound stays in memory while the editor is open.
    private SoundClip? _clip;
    private CancellationTokenSource? _loading;
    private IDisposable? _frames;

    // The fades as the user chose them. They come back when a part that was made shorter becomes longer again.
    private double _chosenFadeIn;
    private double _chosenFadeOut;
    private (double Start, double End, double FadeIn, double FadeOut) _shown;

    // What the user listens to, which can be another part than the one shown now.
    private SoundTrim? _listened;
    private double _listenedStart;

    public TrimViewModel(AppServices services, Sound sound)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(sound);

        _services = services;
        _original = sound;
        _listened = sound.Trim;
        StartField = new(() => Start, MoveStart);
        EndField = new(() => End, MoveEnd);
        LengthField = new(() => End - Start, length => MoveEnd(Start + length));
        FadeInField = new(() => FadeIn, SetFadeIn);
        FadeOutField = new(() => FadeOut, SetFadeOut);
        _fields = [StartField, EndField, LengthField, FadeInField, FadeOutField];
        foreach (var field in _fields)
        {
            field.PropertyChanged += OnFieldChanged;
        }
    }

    /// <summary>
    /// Raised after the part, its fades or <see cref="Peaks"/> changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets a value indicating whether the sound is loaded, so that its trim can be changed.</summary>
    [ObservableProperty]
    public partial bool IsReady { get; private set; }

    /// <summary>Gets a value indicating whether the sound is being loaded.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Gets why there is nothing to trim, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? LoadProblem { get; private set; }

    /// <summary>Gets what is wrong with a time that was typed, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>Gets what came of <see cref="RemoveSilence"/> if nothing changed, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>Gets what the user hears now, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial double? Playhead { get; private set; }

    /// <summary>Gets the sound's peaks from its start to its end, for the picture. Empty until <see cref="IsReady"/>.</summary>
    public IReadOnlyList<SamplePeak> Peaks { get; private set; } = [];

    /// <summary>Gets the length of the whole sound.</summary>
    public double Length => (double)(_clip?.FrameCount ?? 0) / AudioEngineFormat.SampleRate;

    public double Start { get; private set; }

    public double End { get; private set; }

    /// <summary>Gets how long it fades in: what the user chose, or less if the part is too short for it.</summary>
    public double FadeIn { get; private set; }

    /// <summary>Gets how long it fades out, limited like <see cref="FadeIn"/>.</summary>
    public double FadeOut { get; private set; }

    public double MaxStart => Math.Max(0, End - MinPart);

    public double MinEnd => Math.Min(Length, Start + MinPart);

    public TimeField StartField { get; }

    public TimeField EndField { get; }

    public TimeField LengthField { get; }

    public TimeField FadeInField { get; }

    public TimeField FadeOutField { get; }

    /// <summary>Gets a value indicating whether the user changed anything.</summary>
    public bool IsChanged => IsReady && (Start, End, FadeIn, FadeOut) != _shown;

    /// <summary>Gets the trim as it is chosen now.</summary>
    public SoundTrim? Result => !IsChanged
        ? _original.Trim
        : (_original.Trim ?? new()) with { Start = Start, End = End < Length ? End : null, FadeIn = FadeIn, FadeOut = FadeOut };

    /// <summary>
    /// Sets whether the user sees this. Then the sound is loaded, and the playhead moves.
    /// </summary>
    public void Show(bool isShown)
    {
        if (!isShown)
        {
            _frames?.Dispose();
            _frames = null;
            Playhead = null;
            return;
        }

        _frames ??= _services.Poll.Register(OnFrame);
        if (!IsReady && _loading is null)
        {
            _ = LoadAsync();
        }
    }

    /// <summary>Moves the start as near to a time as possible.</summary>
    public void MoveStart(double seconds)
    {
        Start = Math.Clamp(Math.Round(seconds, 3), 0, MaxStart);
        Update();
    }

    /// <summary>Moves the end as near to a time as possible.</summary>
    public void MoveEnd(double seconds)
    {
        // The end of the sound is hardly ever a whole thousandth.
        var end = Math.Clamp(Math.Round(seconds, 3), MinEnd, Length);
        End = end > Length - 0.001 ? Length : end;
        Update();
    }

    /// <summary>Sets the fade in, up to where the fade out begins.</summary>
    public void SetFadeIn(double seconds)
    {
        _chosenFadeOut = FadeOut;
        _chosenFadeIn = Math.Clamp(Math.Round(seconds, 3), 0, Math.Max(0, End - Start - FadeOut));
        Update();
    }

    /// <summary>Sets the fade out, back to where the fade in ends.</summary>
    public void SetFadeOut(double seconds)
    {
        _chosenFadeIn = FadeIn;
        _chosenFadeOut = Math.Clamp(Math.Round(seconds, 3), 0, Math.Max(0, End - Start - FadeIn));
        Update();
    }

    /// <summary>
    /// Makes the text of a field neat after the user has left it, or says what is wrong with it.
    /// </summary>
    public void Leave(TimeField field)
    {
        field.Leave();
        CheckTimes();
    }

    /// <summary>
    /// Finds out whether all that was typed are times, and sets <see cref="Problem"/> if not.
    /// </summary>
    public bool CheckTimes()
    {
        var isRight = !IsReady || !Array.Exists(_fields, field => field.IsWrong);
        Problem = isRight ? null : $"Type a time in minutes and seconds, such as {TimeText.Format(62.5)}.";
        return isRight;
    }

    /// <summary>
    /// Tells which part the user is about to listen to.
    /// </summary>
    public void Follow(SoundTrim? listened)
    {
        _listened = listened;
        _listenedStart = (listened ?? new()).FitTo(Length).Start;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Show(false);
        _loading?.Cancel();
    }

    private static string WhyNot(SoundLoadResult result) => result.Outcome == SoundLoadOutcome.Missing
        ? "The file of this sound is missing, so there is nothing to trim. If you still have the file, add it again and the sound is back as it was."
        : result.Message ?? "This sound could not be loaded. Try again later.";

    private async Task LoadAsync()
    {
        using var loading = _loading = new();
        IsLoading = true;
        LoadProblem = null;
        try
        {
            var loaded = await _services.Session.Cache!.LoadNowAsync(_original.Id, loading.Token);
            if (loaded.Clip is not { FrameCount: > 0 } clip)
            {
                loading.Token.ThrowIfCancellationRequested();
                LoadProblem = WhyNot(loaded);
                return;
            }

            var peaks = await Task.Run(() => clip.MeasurePeaks(Columns, loading.Token), loading.Token);
            loading.Token.ThrowIfCancellationRequested();
            _clip = clip;
            Peaks = peaks;
            Use(_original.Trim ?? new());
            _shown = (Start, End, FadeIn, FadeOut);
            Follow(_listened);
            IsReady = true;
        }
        catch (OperationCanceledException)
        {
            // The editor was closed.
        }
        finally
        {
            _loading = null;
            IsLoading = false;
        }
    }

    private void Use(SoundTrim trim)
    {
        (_chosenFadeIn, _chosenFadeOut) = (trim.FadeIn, trim.FadeOut);
        var part = trim.FitTo(Length);
        (Start, End) = (part.Start, part.End!.Value);
        Update();
    }

    // What follows from the part and the chosen fades.
    private void Update()
    {
        var part = new SoundTrim { Start = Start, End = End, FadeIn = _chosenFadeIn, FadeOut = _chosenFadeOut }.FitTo(Length);
        (FadeIn, FadeOut) = (Math.Round(part.FadeIn, 3), Math.Round(part.FadeOut, 3));
        Note = null;
        foreach (var field in _fields)
        {
            field.Refresh();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Cuts off what cannot be heard at both ends of the part.
    /// </summary>
    [RelayCommand]
    private void RemoveSilence()
    {
        // As it is now: it may have been measured only when the sound was loaded for this.
        var analysis = _services.Session.Snapshot.TryGetSound(_original.Id, out var sound) ? sound.Analysis : null;
        var before = (Start, End);
        if (analysis is not null)
        {
            var start = Math.Max(Start, ((double)analysis.AudibleStartFrame / AudioEngineFormat.SampleRate) - RoomBefore);
            var end = Math.Min(End, ((double)analysis.AudibleEndFrame / AudioEngineFormat.SampleRate) + RoomAfter);
            if (analysis.AudibleEndFrame > analysis.AudibleStartFrame && end > start)
            {
                MoveEnd(end);
                MoveStart(start);
            }
        }

        Note = before == (Start, End) ? "There is no silence to remove." : null;
    }

    /// <summary>
    /// Goes back to the whole sound without fades.
    /// </summary>
    [RelayCommand]
    private void Reset() => Use(new());

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        // It goes as soon as it is corrected, and comes only once the user is done.
        if (Problem is not null)
        {
            CheckTimes();
        }
    }

    private void OnFrame(LiveFrame frame)
    {
        double? playhead = null;
        foreach (var voice in frame.Voices)
        {
            if (LibrarySoundPlayer.IsPreview(voice.Tag)
                && voice.State != VoicePlayState.Ending
                && _services.Playback.TryGetSound(voice.Tag, out var id)
                && id == _original.Id)
            {
                playhead = _listenedStart + voice.Position.TotalSeconds;
            }
        }

        Playhead = IsReady ? playhead : null;
    }
}
