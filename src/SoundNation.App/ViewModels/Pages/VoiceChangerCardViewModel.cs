using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Profiles;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The voice changer on the Microphone page: the switch, its engine, the voices, how the chosen one is used, and what it is doing.
/// </summary>
/// <remarks>It follows the services only between <see cref="Open"/> and <see cref="Close"/>. Voices that are being added go on after that.</remarks>
internal sealed partial class VoiceChangerCardViewModel : ViewModelBase
{
    // For "+12 semitones". All have it, so that they are equally long.
    private const double SliderTextWidth = 104;

    private readonly AppServices _services;
    private readonly VoiceSliderViewModel[] _sliders;
    private CancellationTokenSource? _adding;

    // What is being looked for on the PC, in words.
    private string? _search;
    private bool _isRefreshing;

    public VoiceChangerCardViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Pitch = new(
            () => Changer.Tuning.Pitch,
            value => Changer.Tune(Changer.Tuning with { Pitch = value }),
            value => (Math.Abs(value) == 1 ? Texts.VoiceChanger_SemitonesOne : Texts.VoiceChanger_SemitonesOther).With(value))
        {
            Name = Texts.VoiceChanger_Pitch,
            Minimum = -VoiceTuning.MaxPitch,
            Maximum = VoiceTuning.MaxPitch,
            Step = 1,
            LargeStep = 12,
            TextWidth = SliderTextWidth,
        };
        Accent = Percent(Texts.VoiceChanger_Accent, () => Changer.Tuning.IndexRate, value => Changer.Tuning with { IndexRate = value });

        // The other way round: with the formants further up, it is a smaller person.
        Size = new(
            () => 0 - Changer.Tuning.Formant,
            value => Changer.Tune(Changer.Tuning with { Formant = 0 - value }),
            value => value.ToString("+0;-0;0", CultureInfo.CurrentCulture))
        {
            Name = Texts.VoiceChanger_Size,
            Minimum = -VoiceTuning.MaxFormant,
            Maximum = VoiceTuning.MaxFormant,
            Step = 1,
            LargeStep = 3,
            TextWidth = SliderTextWidth,
        };
        Loudness = Percent(Texts.VoiceChanger_Loudness, () => Changer.Tuning.VolumeRate, value => Changer.Tuning with { VolumeRate = value });
        _sliders = [Pitch, Accent, Size, Loudness];

        VoiceSliderViewModel Percent(string name, Func<double> read, Func<double, VoiceTuning> write) =>
            new(read, value => Changer.Tune(write(value)), value => Texts.Level_Percent.With(value))
            {
                Name = name,
                Scale = 100,
                Minimum = 0,
                Maximum = 100,
                Step = 5,
                LargeStep = 20,
                TextWidth = SliderTextWidth,
            };
    }

    /// <summary>
    /// Gets or sets how the user picks a file or a folder. The card sets it, because only a window can ask.
    /// </summary>
    public Func<VoicePick, Task<string?>> Pick { get; set; } = _ => Task.FromResult<string?>(null);

    /// <summary>Gets or sets what finds the engine in a folder. It runs in the background.</summary>
    public Func<string, string?> FindEngine { get; set; } = EngineFolder.Find;

    /// <summary>Gets or sets what makes a voice of a file. It runs in the background.</summary>
    public Func<string, NewVoice?> FindVoice { get; set; } = VoiceFinder.FromFile;

    /// <summary>Gets or sets what finds the voices in a folder. It runs in the background.</summary>
    public Func<string, ImmutableArray<NewVoice>> FindVoices { get; set; } = VoiceFinder.FindIn;

    /// <summary>Gets or sets a value indicating whether others get the changed voice, or nothing.</summary>
    public bool IsOn
    {
        get => Changer.IsOn;
        set
        {
            if (value != IsOn)
            {
                Changer.SetOn(value);
            }
        }
    }

    /// <summary>Gets a value indicating whether the switch does something. It can always be turned off.</summary>
    public bool CanSwitch => Changer.IsOn || Changer.CanBeOn;

    /// <summary>Gets a value indicating whether to say what is needed, and to ask for the engine.</summary>
    public bool NeedsEngine => Changer.State == VoiceChangingState.NoEngine && Fetch == FetchState.None && _search is null;

    /// <summary>Gets a value indicating whether there is an engine, so that voices are of use.</summary>
    public bool HasEngine => Changer.State is not (VoiceChangingState.NoEngine or VoiceChangingState.PreparingEngine) && Fetching.State != FetchState.Deleting;

    /// <summary>Gets a value indicating whether to show the voices. They can be added while the engine is still being fetched.</summary>
    public bool ShowsVoices => HasEngine || Fetching.State == FetchState.Running || IsAdding;

    /// <summary>Gets what it is doing or what is wrong, or <see langword="null"/> while it is just off.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    /// <summary>Gets a value indicating whether that ends by itself.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether to offer to try again.</summary>
    [ObservableProperty]
    public partial bool CanRetry { get; private set; }

    /// <summary>Gets a value indicating whether to offer to choose the engine again.</summary>
    [ObservableProperty]
    public partial bool CanChooseAgain { get; private set; }

    /// <summary>Gets a value indicating whether voices can be added. One thing at a time.</summary>
    public bool CanAdd => !IsAdding && _search is null;

    /// <summary>Gets the voices by name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoices))]
    public partial IReadOnlyList<StoredVoice> Voices { get; private set; } = [];

    /// <summary>Gets a value indicating whether there is a voice to choose.</summary>
    public bool HasVoices => Voices.Count > 0;

    /// <summary>
    /// Gets or sets the chosen voice. The list sets <see langword="null"/> while its lines change.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoice), nameof(HasAccent), nameof(MoreName))]
    public partial StoredVoice? Voice { get; set; }

    /// <summary>Gets a value indicating whether a voice is chosen.</summary>
    public bool HasVoice => Voice is not null;

    /// <summary>Gets a value indicating whether the voice has an index, which its accent comes from.</summary>
    public bool HasAccent => Voice?.Index is not null;

    /// <summary>Gets the name of the button for what can be done with the voice.</summary>
    public string MoreName => Texts.Outputs_MoreFor.With(Voice?.Name);

    /// <summary>Gets how much higher the voice gets.</summary>
    public VoiceSliderViewModel Pitch { get; }

    /// <summary>Gets how much of the pronunciation is that of the voice.</summary>
    public VoiceSliderViewModel Accent { get; }

    /// <summary>Gets how large the person sounds.</summary>
    public VoiceSliderViewModel Size { get; }

    /// <summary>Gets whether it is as loud as the user speaks, or as the voice was trained.</summary>
    public VoiceSliderViewModel Loudness { get; }

    /// <summary>Gets a value indicating whether the user changed how the voice is used.</summary>
    [ObservableProperty]
    public partial bool IsChanged { get; private set; }

    /// <summary>Gets or sets a value indicating whether what few people need is shown too.</summary>
    [ObservableProperty]
    public partial bool IsMoreOpen { get; set; }

    /// <summary>Gets or sets a value indicating whether the voice comes sooner.</summary>
    public bool HasShortDelay
    {
        get => Changer.HasShortDelay;
        set
        {
            if (value != HasShortDelay)
            {
                Changer.SetShortDelay(value);
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the engine stays loaded while it is off.</summary>
    public bool KeepsReady
    {
        get => Changer.KeepsReady;
        set
        {
            if (value != KeepsReady)
            {
                Changer.SetKeepsReady(value);
            }
        }
    }

    /// <summary>Gets the engine's folder.</summary>
    public string? EnginePath => Changer.EngineFolder;

    /// <summary>Gets a value indicating whether voices are being copied.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd), nameof(ShowsVoices))]
    public partial bool IsAdding { get; private set; }

    /// <summary>Gets that in words.</summary>
    [ObservableProperty]
    public partial string? AddingText { get; private set; }

    /// <summary>Gets how much of them is copied, from 0 to 1.</summary>
    [ObservableProperty]
    public partial double Added { get; private set; }

    /// <summary>Gets that what is chosen here is only for the profile that is on, or <see langword="null"/>.</summary>
    public string? ProfileNote => ProfileTexts.DescribeOwn(_services.Profiles, ProfilePart.Changer);

    private IVoiceChanging Changer => _services.VoiceChanging;

    /// <summary>
    /// Begins to follow the services.
    /// </summary>
    public void Open()
    {
        Changer.Changed += OnChanged;
        Fetching.Changed += OnChanged;
        _services.Audio.Changed += OnChanged;
        _services.Profiles.Changed += OnChanged;
        Refresh();
    }

    /// <summary>
    /// Lets go of the services.
    /// </summary>
    public void Close()
    {
        Changer.Changed -= OnChanged;
        Fetching.Changed -= OnChanged;
        _services.Audio.Changed -= OnChanged;
        _services.Profiles.Changed -= OnChanged;
    }

    /// <summary>
    /// Gives the chosen voice another name, after asking for it.
    /// </summary>
    public async Task RenameAsync()
    {
        if (Voice is { } voice
            && await NameDialog.AskAsync(_services.Dialogs, Texts.VoiceChanger_RenameTitle, voice.Name, name => IsTaken(name, voice.Id), Texts.VoiceChanger_NameTaken, VoiceLibrary.MaxNameLength) is { } name
            && !Changer.Rename(voice.Id, name))
        {
            _services.Notices.Show(Texts.VoiceChanger_NotRenamed);
        }
    }

    /// <summary>
    /// Deletes the chosen voice after a question.
    /// </summary>
    public async Task DeleteAsync()
    {
        if (Voice is { } voice
            && await _services.Dialogs.ConfirmAsync(
                Texts.Common_DeleteNamed.With(voice.Name),
                WithWarning(Texts.VoiceChanger_DeleteText.With(FileSize.Describe(voice.Bytes))),
                Texts.Common_Delete)
            && !await Changer.RemoveAsync(voice.Id))
        {
            _services.Notices.Show(Texts.VoiceChanger_NotDeleted.With(voice.Name));
        }
    }

    [RelayCommand]
    private async Task ChooseEngineAsync()
    {
        if (await PickAsync(VoicePick.Engine) is not { } folder)
        {
            return;
        }

        if (await SearchAsync(Texts.VoiceChanger_Searching, () => FindEngine(folder)) is not { } engine)
        {
            await SayAsync(Texts.VoiceChanger_NotFoundTitle, Texts.VoiceChanger_NotFound);
            return;
        }

        var question = $"{Texts.VoiceChanger_AllowFolder.With(engine)}{Environment.NewLine}{Environment.NewLine}{Texts.VoiceChanger_AllowText}";
        if (!await _services.Dialogs.ConfirmAsync(Texts.VoiceChanger_AllowTitle, question, Texts.VoiceChanger_Allow))
        {
            return;
        }

        if (!await Changer.UseEngineAsync(engine))
        {
            await SayAsync(Texts.VoiceChanger_NotUsableTitle, Texts.VoiceChanger_NotUsable);
            return;
        }

        // What was begun is of no use any more, unless it is what the user has just chosen.
        if (Fetching.State is FetchState.Paused or FetchState.Failed && !Fetching.IsOwn)
        {
            await DeleteEngineAsync();
        }

        // In the folder that was chosen: the voices can be beside the engine.
        if (Changer.Voices.IsEmpty && CanAdd && await SearchAsync(Texts.VoiceChanger_SearchingVoices, () => FindVoices(folder)) is { IsEmpty: false } found)
        {
            await AddAsync(found, Texts.VoiceChanger_AddTitleFound);
        }
    }

    [RelayCommand]
    private async Task RemoveEngineAsync()
    {
        var isOwn = Fetching.IsOwn;
        var text = isOwn ? Texts.Engine_RemoveText.With(FileSize.Describe(EngineList.Current.InstalledBytes)) : Texts.VoiceChanger_RemoveText;
        if (await _services.Dialogs.ConfirmAsync(Texts.VoiceChanger_RemoveTitle, WithWarning(text), Texts.VoiceChanger_RemoveConfirm))
        {
            await (isOwn ? DeleteEngineAsync() : Changer.RemoveEngineAsync());
        }
    }

    [RelayCommand]
    private async Task AddFileAsync()
    {
        if (await PickAsync(VoicePick.Voice) is not { } file)
        {
            return;
        }

        if (await SearchAsync(Texts.VoiceChanger_SearchingVoices, () => FindVoice(file)) is { } voice)
        {
            await AddAsync([voice], Texts.VoiceChanger_AddTitleOne);
        }
        else
        {
            await SayAsync(Texts.VoiceChanger_NoneFoundTitle, Texts.VoiceChanger_NotAVoice);
        }
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (await PickAsync(VoicePick.Folder) is not { } folder)
        {
            return;
        }

        var found = await SearchAsync(Texts.VoiceChanger_SearchingVoices, () => FindVoices(folder));
        if (found.IsEmpty)
        {
            await SayAsync(Texts.VoiceChanger_NoneFoundTitle, Texts.VoiceChanger_NoneFound);
        }
        else
        {
            await AddAsync(found, found.Length == 1 ? Texts.VoiceChanger_AddTitleOne : Texts.VoiceChanger_AddTitleOther);
        }
    }

    [RelayCommand]
    private void CancelAdding() => _adding?.Cancel();

    [RelayCommand]
    private void Retry() => Changer.Retry();

    [RelayCommand]
    private void Undo()
    {
        if (Voice is { } voice)
        {
            Changer.Tune(voice.Tuning.Clamp());
        }
    }

    partial void OnVoiceChanged(StoredVoice? value)
    {
        if (!_isRefreshing && value is not null)
        {
            Changer.Choose(value.Id);
        }
    }

    private async Task<string?> PickAsync(VoicePick pick)
    {
        try
        {
            return await Pick(pick);
        }
        catch (COMException)
        {
            _services.Notices.Show(Texts.Editor_PickerFailed);
            return null;
        }
    }

    private Task<T> SearchAsync<T>(string text, Func<T> find) => SearchAsync(text, () => Task.Run(find));

    private async Task<T> SearchAsync<T>(string text, Func<Task<T>> find)
    {
        _search = text;
        Refresh();
        try
        {
            return await find();
        }
        finally
        {
            _search = null;
            Refresh();
        }
    }

    private async Task AddAsync(ImmutableArray<NewVoice> found, string title)
    {
        var form = new VoiceForm(found, name => IsTaken(name, except: null));
        if (await _services.Dialogs.ShowAsync(form.CreateDialog(title)) != FAContentDialogResult.Primary)
        {
            return;
        }

        var voices = form.Chosen;
        await AddAsync(voices.Length, (progress, cancellation) => Changer.AddAsync(voices, progress, cancellation));
    }

    // Shows how far it is, and what came of it.
    private async Task AddAsync(int count, Func<IProgress<double>, CancellationToken, Task<int>> add)
    {
        using var cancellation = new CancellationTokenSource();
        _adding = cancellation;
        (Added, AddingText) = (0, TextFormat.Count(count, Texts.VoiceChanger_AddingOne, Texts.VoiceChanger_AddingOther));
        IsAdding = true;
        int added;
        string? problem = null;
        try
        {
            added = await add(new Progress<double>(Report), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (FetchException exception)
        {
            (added, problem) = (0, FetchTexts.Describe(exception.Problem));
        }
        finally
        {
            _adding = null;
            IsAdding = false;
            AddingText = null;
        }

        if (added == count)
        {
            _services.Notices.Show(TextFormat.Count(added, Texts.VoiceChanger_AddedOne, Texts.VoiceChanger_AddedOther));
        }
        else if (!cancellation.IsCancellationRequested)
        {
            await SayAsync(Texts.VoiceChanger_NotAddedTitle, problem ?? Texts.VoiceChanger_NotAdded.With(added, count));
        }

        void Report(double progress)
        {
            // The last ones can come after the end.
            if (_adding == cancellation)
            {
                Added = progress;
            }
        }
    }

    private bool IsTaken(string name, string? except) =>
        Changer.Voices.Any(voice => voice.Id != except && string.Equals(voice.Name, name, StringComparison.OrdinalIgnoreCase));

    private string WithWarning(string text) => IsOn ? $"{text} {Texts.VoiceChanger_TurnsOff}" : text;

    private Task<FAContentDialogResult> SayAsync(string title, string text) => _services.Dialogs.ShowAsync(PackDialogs.CreateNote(title, text));

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        _isRefreshing = true;
        if (!Changer.Voices.SequenceEqual(Voices))
        {
            Voices = Changer.Voices;
        }

        Voice = Changer.Voice;
        _isRefreshing = false;
        IsChanged = Voice is { } voice && voice.Tuning.Clamp() != Changer.Tuning;

        // Without a microphone nothing is loaded or tried, but an engine and a voice can be chosen.
        var state = Changer.State;
        var isAsleep = !_services.Audio.IsMicrophoneOn && state is not (VoiceChangingState.NoEngine or VoiceChangingState.PreparingEngine or VoiceChangingState.NoVoice);
        var hasFailed = state == VoiceChangingState.Failed && !isAsleep;
        Status = _search ?? (isAsleep ? IsOn ? Texts.VoiceChanger_MicrophoneOff : null : Describe(state));
        IsBusy = _search is not null || (!isAsleep && (state == VoiceChangingState.PreparingEngine || (IsOn && state != VoiceChangingState.Ready && !state.NeedsUser())));
        var lacksEngine = hasFailed && Changer.Problem is VoiceChangingProblem.EngineMissing or VoiceChangingProblem.EngineNotAllowed;
        CanGetAgain = lacksEngine && Fetching.IsOwn;
        CanChooseAgain = lacksEngine && !CanGetAgain;
        CanRetry = hasFailed && Changer.Problem is VoiceChangingProblem.None or VoiceChangingProblem.Engine or VoiceChangingProblem.GraphicsCard
            or VoiceChangingProblem.Memory or VoiceChangingProblem.NoAnswer;

        OnPropertyChanged(nameof(ProfileNote));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(CanSwitch));
        OnPropertyChanged(nameof(NeedsEngine));
        OnPropertyChanged(nameof(HasEngine));
        OnPropertyChanged(nameof(ShowsVoices));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(HasShortDelay));
        OnPropertyChanged(nameof(KeepsReady));
        OnPropertyChanged(nameof(EnginePath));
        foreach (var slider in _sliders)
        {
            slider.Refresh();
        }

        RefreshFetch();
    }

    // Whole sentences, one after the other.
    private string? Describe(VoiceChangingState state)
    {
        var text = state switch
        {
            VoiceChangingState.PreparingEngine => Texts.VoiceChanger_Preparing,
            VoiceChangingState.NoVoice => HasVoices ? Texts.VoiceChanger_NoVoiceChosen : HasFreeVoices ? Texts.FreeVoices_None : Texts.VoiceChanger_NoVoices,
            VoiceChangingState.Starting => Texts.VoiceChanger_Starting,
            VoiceChangingState.Loading => Texts.VoiceChanger_Loading,
            VoiceChangingState.Off when IsOn => Texts.VoiceChanger_Loading,
            VoiceChangingState.Ready when Changer.HasGaps => Changer.HasShortDelay ? Texts.VoiceChanger_GapsShortDelay : Texts.VoiceChanger_Gaps,
            VoiceChangingState.Ready => Texts.VoiceChanger_Ready,
            VoiceChangingState.Failed => Changer.Problem switch
            {
                VoiceChangingProblem.EngineMissing => Fetching.IsOwn ? Texts.Engine_OwnMissing : Texts.VoiceChanger_EngineMissing,
                VoiceChangingProblem.EngineNotAllowed => Fetching.IsOwn ? Texts.Engine_OwnNotAllowed : Texts.VoiceChanger_EngineNotAllowed,
                VoiceChangingProblem.GraphicsCard => Texts.VoiceChanger_GraphicsCard,
                VoiceChangingProblem.Memory => Texts.VoiceChanger_Memory,
                VoiceChangingProblem.NoAnswer => Texts.VoiceChanger_NoAnswer,
                VoiceChangingProblem.VoiceMissing => Texts.VoiceChanger_VoiceMissing,
                VoiceChangingProblem.Voice => Texts.VoiceChanger_VoiceUnusable,
                VoiceChangingProblem.Index => Texts.VoiceChanger_IndexUnusable,
                _ => Texts.VoiceChanger_EngineFailed,
            },
            _ => null,
        };
        return IsOn && (state.NeedsUser() || state == VoiceChangingState.PreparingEngine) ? $"{text} {Texts.VoiceChanger_Silent}".TrimStart() : text;
    }
}
