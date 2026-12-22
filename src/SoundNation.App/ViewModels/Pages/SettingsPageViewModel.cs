using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One line in a list of numbers with names.
/// </summary>
internal sealed record SettingChoice(string Name, double Value)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// Settings: the window, the sounds, the audio engine, updates, help, and the version. A setting is saved as soon as it changes;
/// the status strip says so when that fails.
/// </summary>
internal sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly SettingChoice[] _loudnesses = [new(Texts.Settings_Quieter, -23), new(Texts.Settings_Normal, -18), new(Texts.Settings_Louder, -14)];

    private readonly SettingChoice[] _memories =
    [
        new(Texts.Settings_Megabytes.With(512), 512),
        new(Texts.Settings_GigabytesRecommended.With(1), SoundSettings.DefaultMemoryBudgetMb),
        new(Texts.Settings_Gigabytes.With(2), 2048),
        new(Texts.Settings_Gigabytes.With(4), 4096),
        new(Texts.Settings_Gigabytes.With(8), 8192),
    ];

    private readonly SettingChoice[] _buffers =
    [
        new(Texts.Settings_Buffer20, 20),
        new(Texts.Settings_Buffer40, AudioSettings.DefaultBufferMilliseconds),
        new(Texts.Settings_Buffer60, 60),
        new(Texts.Settings_Buffer100, 100),
    ];

    private readonly AppServices _services;
    private IDisposable? _poll;

    public SettingsPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Startup = new(services);
        Updates = new(services);
    }

    /// <summary>Gets the switches for starting with Windows.</summary>
    public StartupSettingsViewModel Startup { get; }

    /// <summary>Gets the card about updates.</summary>
    public UpdatesCardViewModel Updates { get; }

    public string ProductName => _services.Info.ProductName;

    public string Version => _services.Info.DisplayVersion;

    /// <summary>Gets the backups, which have a card and a view model of their own.</summary>
    public BackupsCardViewModel Backups => field ??= new(_services);

    /// <summary>
    /// Gets or sets a value indicating whether closing the window keeps the app running in the
    /// notification area.
    /// </summary>
    public bool CloseToTray
    {
        get => _services.Settings.Current.CloseToTray;
        set => _services.Settings.Save(settings => settings with { CloseToTray = value });
    }

    /// <summary>
    /// Gets or sets a value indicating whether the window is drawn on the CPU instead of the GPU.
    /// Takes effect at the next start.
    /// </summary>
    public bool LowImpactMode
    {
        get => _services.Settings.Current.LowImpactMode;
        set => _services.Settings.Save(settings => settings with { LowImpactMode = value });
    }

    /// <summary>Gets or sets a value indicating whether a sound that starts stops the one that plays.</summary>
    public bool OneAtATime
    {
        get => _services.Settings.Current.Sounds.OneAtATime;
        set => SaveSounds(sounds => sounds with { OneAtATime = value });
    }

    /// <summary>Gets or sets a value indicating whether sounds are made about equally loud.</summary>
    public bool Normalize
    {
        get => _services.Settings.Current.Sounds.EffectiveNormalize;
        set => SaveSounds(sounds => sounds with { Normalize = value });
    }

    /// <summary>Gets how loud to make sounds, to choose from.</summary>
    public IReadOnlyList<SettingChoice> LoudnessChoices =>
        With(_loudnesses, _services.Settings.Current.Sounds.EffectiveTargetLufs, value => Texts.Settings_Lufs.With(value));

    /// <summary>Gets or sets how loud to make sounds. The list sets <see langword="null"/> while its lines change.</summary>
    public SettingChoice? Loudness
    {
        get => Find(LoudnessChoices, _services.Settings.Current.Sounds.EffectiveTargetLufs);
        set => SaveSounds(sounds => value is null ? sounds : sounds with { TargetLufs = value.Value });
    }

    /// <summary>Gets how much memory sounds may use, to choose from.</summary>
    public IReadOnlyList<SettingChoice> MemoryChoices => With(_memories, MemoryMb, value => Texts.Settings_Megabytes.With(value));

    /// <summary>Gets or sets how much memory sounds may use.</summary>
    public SettingChoice? Memory
    {
        get => Find(MemoryChoices, MemoryMb);
        set => SaveSounds(sounds => value is null ? sounds : sounds with { MemoryBudgetMb = (int)value.Value });
    }

    /// <summary>Gets the lengths of the engine's buffer to choose from.</summary>
    public IReadOnlyList<SettingChoice> BufferChoices => With(_buffers, BufferMilliseconds, value => Texts.Settings_Milliseconds.With(value));

    /// <summary>Gets or sets the length of the engine's buffer. Another one opens the devices again.</summary>
    public SettingChoice? Buffer
    {
        get => Find(BufferChoices, BufferMilliseconds);
        set
        {
            if (value is not null && value.Value != BufferMilliseconds)
            {
                _services.Settings.Save(settings => settings with
                {
                    Audio = settings.Audio with { BufferMilliseconds = (int)value.Value },
                });
            }
        }
    }

    /// <summary>Gets how often the sound had a gap since the engine started.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GlitchText))]
    public partial long Glitches { get; private set; }

    /// <summary>Gets <see cref="Glitches"/> in words.</summary>
    public string GlitchText => Glitches == 0 ? Texts.Settings_GapsNone : TextFormat.Count(Glitches, Texts.Settings_GapsOne, Texts.Settings_GapsOther);

    private double MemoryMb => _services.Settings.Current.Sounds.EffectiveMemoryBudgetBytes >> 20;

    private double BufferMilliseconds => _services.Settings.Current.Audio.EffectiveBufferDuration.TotalMilliseconds;

    public override void OnNavigatedTo()
    {
        _services.Settings.Changed += OnSettingsChanged;
        _poll = _services.Poll.Register(_ => Glitches = _services.Engine.GlitchCount);
        Glitches = _services.Engine.GlitchCount;
        OnSettingsChanged(this, EventArgs.Empty);
        Startup.Refresh();
        Updates.Attach();
    }

    public override void OnNavigatedFrom()
    {
        _services.Settings.Changed -= OnSettingsChanged;
        _poll?.Dispose();
        _poll = null;
        Updates.Detach();
    }

    // A number that somebody wrote into the settings file stays, and shows as a line of its own.
    private static SettingChoice[] With(SettingChoice[] choices, double value, Func<double, string> name) =>
        Array.Exists(choices, choice => choice.Value == value) ? choices : [.. choices, new(name(value), value)];

    private static SettingChoice? Find(IReadOnlyList<SettingChoice> choices, double value) => choices.FirstOrDefault(choice => choice.Value == value);

    private void SaveSounds(Func<SoundSettings, SoundSettings> change)
    {
        // The lists write back what they were just told to show.
        if (change(_services.Settings.Current.Sounds) != _services.Settings.Current.Sounds)
        {
            _services.Settings.Save(settings => settings with { Sounds = change(settings.Sounds) });
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CloseToTray));
        OnPropertyChanged(nameof(LowImpactMode));
        OnPropertyChanged(nameof(Normalize));
        OnPropertyChanged(nameof(LoudnessChoices));
        OnPropertyChanged(nameof(Loudness));
        OnPropertyChanged(nameof(MemoryChoices));
        OnPropertyChanged(nameof(Memory));
        OnPropertyChanged(nameof(BufferChoices));
        OnPropertyChanged(nameof(Buffer));
    }

    // The folder that holds the sounds, the logs and what else belongs to the app.
    [RelayCommand]
    private Task OpenDataFolderAsync() => OpenFolderAsync(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_services.Paths.LibraryDirectory))!);

    [RelayCommand]
    private Task OpenLogFolderAsync() => OpenFolderAsync(_services.Paths.LogsDirectory);

    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        // Only the list says which device is a virtual cable.
        await _services.Devices.Load();
        var text = DiagnosticsReport.Create(_services, PersonalData.Current);
        _services.Notices.Show(await _services.Dialogs.CopyTextAsync(text)
            ? Texts.Settings_DiagnosticsCopied
            : Texts.Settings_DiagnosticsFailed);
    }

    private async Task OpenFolderAsync(string folder)
    {
        if (!await _services.Dialogs.OpenAsync(new Uri(folder)))
        {
            _services.Notices.Show(Texts.Common_FolderFailed.With(folder));
        }
    }
}
