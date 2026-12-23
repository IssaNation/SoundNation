using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Hotkeys;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// All hotkeys: those of the program and those of the sounds. A change works at once.
/// </summary>
internal sealed partial class HotkeysPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public HotkeysPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        StopAll = new(services, HotkeyAction.StopAll);
        MuteMicrophone = new(services, HotkeyAction.MuteMicrophone);
        HearYourself = new(services, HotkeyAction.HearYourself);
        Pause = new(services, HotkeyAction.Pause);
        SwitchOutput = new(services, HotkeyAction.SwitchOutput);
        VoiceChanger = new(services, HotkeyAction.VoiceChanger);
        Mixer = [.. HotkeyService.Actions.Where(action => action is >= HotkeyAction.GameLouder and <= HotkeyAction.MuteEverything).Select(action => new MixerHotkey(services.Hotkeys.NameOf(action), new(services, action)))];
    }

    public HotkeyBoxViewModel StopAll { get; }

    public HotkeyBoxViewModel MuteMicrophone { get; }

    public HotkeyBoxViewModel HearYourself { get; }

    public HotkeyBoxViewModel Pause { get; }

    public HotkeyBoxViewModel SwitchOutput { get; }

    public HotkeyBoxViewModel VoiceChanger { get; }

    /// <summary>Gets the hotkeys for the volume of other apps.</summary>
    public IReadOnlyList<MixerHotkey> Mixer { get; }

    /// <summary>Gets or sets a value indicating whether hotkeys work.</summary>
    public bool IsOn
    {
        get => !_services.Hotkeys.IsPaused;
        set
        {
            if (value != IsOn)
            {
                _services.Hotkeys.IsPaused = !value;
            }
        }
    }

    /// <summary>Gets why no hotkey works, or <see langword="null"/>.</summary>
    public string? Failure => _services.Hotkeys.Failure;

    /// <summary>Gets where hotkeys do not work, or <see langword="null"/>.</summary>
    public string? BlockedText => Failure is null && _services.Hotkeys.BlockedBy is { } program
        ? Texts.Hotkeys_Blocked.With(program)
        : null;

    /// <summary>Gets or sets a value indicating whether a tone tells what the hotkey did to the microphone.</summary>
    public bool MuteTones
    {
        get => _services.Settings.Current.Hotkeys.EffectiveMuteTones;
        set
        {
            if (value != MuteTones)
            {
                _services.Settings.Save(settings => settings with { Hotkeys = settings.Hotkeys with { MuteTones = value } });
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the screen shows for a moment what a hotkey changed.</summary>
    public bool ShowChanges
    {
        get => _services.Settings.Current.Hotkeys.EffectiveShowChanges;
        set
        {
            if (value != ShowChanges)
            {
                _services.Settings.Save(settings => settings with { Hotkeys = settings.Hotkeys with { ShowChanges = value } });
            }
        }
    }

    /// <summary>Gets the sounds that have a hotkey, or had one when the page was opened, by name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<HotkeyRow> Sounds { get; private set; } = [];

    /// <summary>Gets a value indicating whether to say how a sound gets a hotkey.</summary>
    public bool IsEmpty => Sounds.Count == 0;

    /// <summary>Gets why the hotkeys of sounds cannot be changed, or <see langword="null"/>.</summary>
    public string? SoundObstacle => IsEmpty ? null : _services.Session.EditObstacle;

    public override void OnNavigatedTo()
    {
        // It is raised for every change of the settings and the library too.
        _services.Hotkeys.Changed += OnChanged;
        Sounds = [];
        OnChanged(this, EventArgs.Empty);
    }

    public override void OnNavigatedFrom()
    {
        _services.Hotkeys.Changed -= OnChanged;
        foreach (var hotkey in Boxes())
        {
            hotkey.EndCapture();
        }
    }

    private IEnumerable<HotkeyBoxViewModel> Boxes() => Sounds.Select(row => row.Hotkey).Concat(Mixer.Select(row => row.Hotkey)).Prepend(SwitchOutput).Prepend(VoiceChanger).Prepend(Pause).Prepend(HearYourself).Prepend(MuteMicrophone).Prepend(StopAll);

    private void OnChanged(object? sender, EventArgs e)
    {
        RefreshSounds();
        foreach (var hotkey in Boxes())
        {
            hotkey.Refresh();
        }

        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(Failure));
        OnPropertyChanged(nameof(BlockedText));
        OnPropertyChanged(nameof(MuteTones));
        OnPropertyChanged(nameof(ShowChanges));
        OnPropertyChanged(nameof(SoundObstacle));
    }

    // A sound whose hotkey was cleared or moved here stays, so that the keyboard keeps its place and the user can
    // give it another one.
    private void RefreshSounds()
    {
        var before = Sounds.ToDictionary(row => row.Sound.Id);
        var rows = new List<HotkeyRow>();
        foreach (var sound in _services.Session.Snapshot.Sounds)
        {
            if (before.TryGetValue(sound.Id, out var row))
            {
                row.Sound = sound;
                rows.Add(row);
            }
            else if (sound.Hotkey is { Chord.IsEmpty: false })
            {
                rows.Add(new(_services, sound));
            }
        }

        rows.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Sound.Name, right.Sound.Name) is not 0 and var order
            ? order
            : left.Sound.Id.Value.CompareTo(right.Sound.Id.Value));
        if (!rows.SequenceEqual(Sounds))
        {
            Sounds = rows;
        }
    }

    [RelayCommand]
    private void OpenSoundboard() => _services.NavigateTo(AppPage.Soundboard);
}

/// <summary>
/// A hotkey of the mixer with what it does.
/// </summary>
internal sealed record MixerHotkey(string Name, HotkeyBoxViewModel Hotkey);
