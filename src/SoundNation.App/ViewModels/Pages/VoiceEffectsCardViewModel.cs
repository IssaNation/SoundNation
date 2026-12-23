using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The effects on the user's voice, on the Microphone page: the switch, the presets, a row for each effect, and trying
/// them without being heard.
/// </summary>
/// <remarks>It follows the services only between <see cref="Open"/> and <see cref="Close"/>.</remarks>
internal sealed partial class VoiceEffectsCardViewModel : ViewModelBase
{
    /// <summary>The most characters in the name of a preset.</summary>
    internal const int MaxNameLength = 40;

    private readonly AppServices _services;
    private bool _isRefreshing;

    public VoiceEffectsCardViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Strength = new(this, effects => effects.NoiseSuppressionStrength, (effects, value) => effects with { NoiseSuppressionStrength = value }, Texts.Level_Percent)
        {
            Name = Texts.VoiceEffects_Strength,
            FullName = Texts.VoiceEffects_StrengthName,
            Scale = 100,
            Minimum = 0,
            Maximum = 100,
            Step = 5,
            LargeStep = 20,
        };
        Threshold = new(this, effects => effects.GateThreshold, (effects, value) => effects with { GateThreshold = value }, Texts.VoiceEffects_Decibels)
        {
            Name = Texts.VoiceEffects_Threshold,
            FullName = Texts.VoiceEffects_ThresholdName,
            Minimum = VoiceEffects.MinGateThreshold,
            Maximum = VoiceEffects.MaxGateThreshold,
            Step = 1,
            LargeStep = 6,
        };
        Amount = new(this, effects => effects.CompressorAmount, (effects, value) => effects with { CompressorAmount = value }, Texts.Level_Percent)
        {
            Name = Texts.VoiceEffects_Amount,
            FullName = Texts.VoiceEffects_AmountName,
            Scale = 100,
            Minimum = 0,
            Maximum = 100,
            Step = 5,
            LargeStep = 20,
        };
        Gain = new(this, effects => effects.Gain, (effects, value) => effects with { Gain = value }, Texts.VoiceEffects_DecibelsMore)
        {
            Name = Texts.VoiceEffects_Gain,
            Minimum = VoiceEffects.MinGain,
            Maximum = VoiceEffects.MaxGain,
            Step = 1,
            LargeStep = 3,
        };
        Tones =
        [
            Tone(Texts.VoiceEffects_Bass, effects => effects.Bass, (effects, value) => effects with { Bass = value }),
            Tone(Texts.VoiceEffects_Warmth, effects => effects.Warmth, (effects, value) => effects with { Warmth = value }),
            Tone(Texts.VoiceEffects_Mids, effects => effects.Mids, (effects, value) => effects with { Mids = value }),
            Tone(Texts.VoiceEffects_Clarity, effects => effects.Clarity, (effects, value) => effects with { Clarity = value }),
            Tone(Texts.VoiceEffects_Brightness, effects => effects.Brightness, (effects, value) => effects with { Brightness = value }),
        ];

        VoiceSliderViewModel Tone(string name, Func<VoiceEffects, double> read, Func<VoiceEffects, double, VoiceEffects> write) =>
            new(this, read, write, Texts.VoiceEffects_DecibelsMore)
            {
                Name = name,
                Minimum = -VoiceEffects.MaxTone,
                Maximum = VoiceEffects.MaxTone,
                Step = 1,
                LargeStep = 3,
            };
    }

    /// <summary>Gets the values as they are now, a slider that is being moved included.</summary>
    public VoiceEffects Effects => Voice.ChosenEffects;

    /// <summary>Gets or sets a value indicating whether the effects are on.</summary>
    public bool IsOn
    {
        get => Voice.IsOn;
        set
        {
            if (value != IsOn)
            {
                // With the values as they are, so that a preset that is another one in a later version does not change the user's voice.
                var effects = Effects;
                _services.Audio.ChangeVoice(voice => voice with { On = value, Preset = voice.Preset ?? VoicePresets.ClearId, Effects = voice.Effects.With(effects) });
            }
        }
    }

    /// <summary>Gets the presets to choose from, the user's own last.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<VoicePreset> Presets { get; private set; } = [];

    /// <summary>
    /// Gets or sets the preset the values were taken from, if there is one. The list sets <see langword="null"/> while its lines change.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwn), nameof(MoreName))]
    public partial VoicePreset? Preset { get; set; }

    /// <summary>Gets a value indicating whether the user made the preset.</summary>
    public bool IsOwn => Preset is { IsOwn: true };

    /// <summary>Gets the name of the button for what can be done with the preset.</summary>
    public string MoreName => Texts.Outputs_MoreFor.With(Preset?.Name);

    /// <summary>Gets a value indicating whether the values are not those of the preset any more.</summary>
    [ObservableProperty]
    public partial bool IsChanged { get; private set; }

    public bool HasNoiseSuppression
    {
        get => Effects.NoiseSuppression;
        set => Turn(Effects with { NoiseSuppression = value });
    }

    public bool HasGate
    {
        get => Effects.Gate;
        set => Turn(Effects with { Gate = value });
    }

    public bool HasCompressor
    {
        get => Effects.Compressor;
        set => Turn(Effects with { Compressor = value });
    }

    public bool HasEqualizer
    {
        get => Effects.Equalizer;
        set => Turn(Effects with { Equalizer = value });
    }

    public bool HasLowCut
    {
        get => Effects.LowCut;
        set => Turn(Effects with { LowCut = value });
    }

    /// <summary>Gets how far noise is turned down.</summary>
    public VoiceSliderViewModel Strength { get; }

    /// <summary>Gets the level that opens the gate.</summary>
    public VoiceSliderViewModel Threshold { get; }

    /// <summary>Gets how much the voice is evened out.</summary>
    public VoiceSliderViewModel Amount { get; }

    public VoiceSliderViewModel Gain { get; }

    /// <summary>Gets the bands of the equalizer, the lowest first.</summary>
    public IReadOnlyList<VoiceSliderViewModel> Tones { get; }

    /// <summary>Gets how loud the voice is where the gate looks at it: linear, 1 is full scale.</summary>
    [ObservableProperty]
    public partial double GatePeak { get; private set; }

    /// <summary>Gets or sets a value indicating whether what few people need is shown too.</summary>
    [ObservableProperty]
    public partial bool IsMoreOpen { get; set; }

    /// <summary>Gets or sets a value indicating whether only the user hears the microphone.</summary>
    public bool IsOnlyForMe
    {
        get => _services.Audio.IsOnlyForMe;
        set => _services.Audio.SetOnlyForMe(value);
    }

    /// <summary>Gets a value indicating whether that can be switched.</summary>
    public bool CanBeOnlyForMe => _services.Audio.CanBeOnlyForMe;

    /// <summary>Gets a value indicating whether to show it: also while it is on without the effects, to hear the difference.</summary>
    public bool OffersOnlyForMe => IsOn || IsOnlyForMe;

    /// <summary>Gets what it does, or what is missing for it.</summary>
    public string OnlyForMeHint => CanBeOnlyForMe ? Texts.OnlyForMe_Hint : Texts.OnlyForMe_NotNow;

    private VoiceSettings Voice => _services.Audio.Voice;

    /// <summary>
    /// Begins to follow the services.
    /// </summary>
    public void Open()
    {
        _services.Audio.Changed += OnChanged;
        _services.Audio.StatusChanged += OnChanged;
        _services.Poll.WindowVisibleChanged += OnWindowVisibleChanged;
        OnChanged(this, EventArgs.Empty);
    }

    /// <summary>
    /// Lets go of the services, and ends that only the user hears the microphone: nobody would see that it is so.
    /// </summary>
    public void Close()
    {
        _services.Audio.SetOnlyForMe(false);
        _services.Audio.Changed -= OnChanged;
        _services.Audio.StatusChanged -= OnChanged;
        _services.Poll.WindowVisibleChanged -= OnWindowVisibleChanged;
    }

    /// <summary>
    /// Shows how loud the voice is now.
    /// </summary>
    /// <param name="peak">The level where the gate looks at it, linear.</param>
    public void ShowGate(double peak) => GatePeak = peak;

    /// <summary>
    /// Uses the values with that of a slider that is moved.
    /// </summary>
    public void Move(VoiceEffects effects) => _services.Audio.MoveEffects(effects);

    /// <summary>
    /// Gives the user's own preset another name, after asking for it.
    /// </summary>
    public async Task RenameAsync()
    {
        if (Preset is { IsOwn: true } preset && await AskNameAsync(Texts.VoiceEffects_RenameTitle, preset) is { } name)
        {
            _services.Audio.ChangeVoice(voice => voice with
            {
                Presets = [.. voice.Presets.Select(own => own.Id == preset.Id ? own with { Name = name } : own)],
            });
        }
    }

    /// <summary>
    /// Deletes the user's own preset after a question. The voice stays as it is.
    /// </summary>
    public async Task DeleteAsync()
    {
        if (Preset is { IsOwn: true } preset
            && await _services.Dialogs.ConfirmAsync(Texts.Common_DeleteNamed.With(preset.Name), Texts.VoiceEffects_DeleteText, Texts.Common_Delete))
        {
            _services.Audio.ChangeVoice(voice => voice with
            {
                Presets = voice.Presets.RemoveAll(own => own.Id == preset.Id),
                Preset = voice.Preset == preset.Id ? VoicePresets.NoneId : voice.Preset,
            });
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (await AskNameAsync(Texts.VoiceEffects_SaveTitle, renamed: null) is { } name)
        {
            var preset = new VoicePresetSettings { Id = Guid.NewGuid().ToString("N"), Name = name, Effects = new VoiceEffectSettings().With(Effects) };
            _services.Audio.ChangeVoice(voice => voice with { Presets = voice.Presets.Add(preset), Preset = preset.Id });
        }
    }

    [RelayCommand]
    private void GoBack()
    {
        if (Voice.ChosenPreset is { } preset)
        {
            Use(preset);
        }
    }

    partial void OnPresetChanged(VoicePreset? value)
    {
        if (!_isRefreshing && value is not null)
        {
            Use(value);
        }
    }

    private void Use(VoicePreset preset) =>
        _services.Audio.ChangeVoice(voice => voice with { Preset = preset.Id, Effects = voice.Effects.With(preset.Effects) });

    private void Turn(VoiceEffects effects)
    {
        if (effects != Effects)
        {
            _services.Audio.ChangeVoice(voice => voice with { Effects = voice.Effects.With(effects) });
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        _isRefreshing = true;
        var presets = Voice.AllPresets;
        if (!presets.SequenceEqual(Presets))
        {
            Presets = presets;
        }

        Preset = Voice.ChosenPreset;
        _isRefreshing = false;
        IsChanged = Preset is { } preset && preset.Effects != Effects;

        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(HasNoiseSuppression));
        OnPropertyChanged(nameof(HasGate));
        OnPropertyChanged(nameof(HasCompressor));
        OnPropertyChanged(nameof(HasEqualizer));
        OnPropertyChanged(nameof(HasLowCut));
        OnPropertyChanged(nameof(IsOnlyForMe));
        OnPropertyChanged(nameof(CanBeOnlyForMe));
        OnPropertyChanged(nameof(OffersOnlyForMe));
        OnPropertyChanged(nameof(OnlyForMeHint));
        foreach (var slider in (IEnumerable<VoiceSliderViewModel>)[Strength, Threshold, Amount, Gain, .. Tones])
        {
            slider.Refresh();
        }
    }

    // Hidden, minimised or closed to the notification area.
    private void OnWindowVisibleChanged(object? sender, EventArgs e)
    {
        if (!_services.Poll.IsWindowVisible)
        {
            _services.Audio.SetOnlyForMe(false);
        }
    }

    // A name that is empty, or that another preset has, cannot be saved.
    private async Task<string?> AskNameAsync(string title, VoicePreset? renamed)
    {
        var box = new TextBox { Text = renamed?.Name, PlaceholderText = Texts.Common_Name, MaxLength = MaxNameLength };
        AutomationProperties.SetName(box, Texts.Common_Name);
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap };
        LiveText.SetIsOn(problem, true);
        LiveText.SetFollowsTyping(problem, true);
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new StackPanel { Spacing = 8, Children = { box, problem } },
            PrimaryButtonText = Texts.Common_Save,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        DeviceNameDialog.TakeName(dialog, box);
        box.TextChanged += (_, _) => Check();
        Check();
        return await _services.Dialogs.ShowAsync(dialog) == FAContentDialogResult.Primary && Check() ? Name() : null;

        string Name() => box.Text?.Trim() ?? "";

        bool Check()
        {
            var isTaken = Voice.AllPresets.Any(preset => preset.Id != renamed?.Id && string.Equals(preset.Name, Name(), StringComparison.OrdinalIgnoreCase));
            problem.Text = isTaken ? Texts.VoiceEffects_NameTaken : null;
            problem.IsVisible = isTaken;
            return dialog.IsPrimaryButtonEnabled = Name().Length > 0 && !isTaken;
        }
    }
}
