using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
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
    private static readonly SettingChoice[] Loudnesses = [new("Quieter", -23), new("Normal", -18), new("Louder", -14)];

    private static readonly SettingChoice[] Memories =
        [new("512 MB", 512), new("1 GB (recommended)", SoundSettings.DefaultMemoryBudgetMb), new("2 GB", 2048), new("4 GB", 4096), new("8 GB", 8192)];

    private static readonly SettingChoice[] Buffers =
    [
        new("20 ms: fastest, for a strong PC", 20),
        new("40 ms (recommended)", AudioSettings.DefaultBufferMilliseconds),
        new("60 ms: safer", 60),
        new("100 ms: safest, sounds start later", 100),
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
        With(Loudnesses, _services.Settings.Current.Sounds.EffectiveTargetLufs, value => $"{value:0.#} LUFS");

    /// <summary>Gets or sets how loud to make sounds. The list sets <see langword="null"/> while its lines change.</summary>
    public SettingChoice? Loudness
    {
        get => Find(LoudnessChoices, _services.Settings.Current.Sounds.EffectiveTargetLufs);
        set => SaveSounds(sounds => value is null ? sounds : sounds with { TargetLufs = value.Value });
    }

    /// <summary>Gets how much memory sounds may use, to choose from.</summary>
    public IReadOnlyList<SettingChoice> MemoryChoices => With(Memories, MemoryMb, value => $"{value} MB");

    /// <summary>Gets or sets how much memory sounds may use.</summary>
    public SettingChoice? Memory
    {
        get => Find(MemoryChoices, MemoryMb);
        set => SaveSounds(sounds => value is null ? sounds : sounds with { MemoryBudgetMb = (int)value.Value });
    }

    /// <summary>Gets the lengths of the engine's buffer to choose from.</summary>
    public IReadOnlyList<SettingChoice> BufferChoices => With(Buffers, BufferMilliseconds, value => $"{value} ms");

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
    public string GlitchText => Glitches switch
    {
        0 => "No gaps in the sound since SoundNation started.",
        1 => "1 gap in the sound since SoundNation started.",
        _ => $"{Glitches} gaps in the sound since SoundNation started.",
    };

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
            ? "Diagnostics copied. Paste them where you ask for help."
            : "The diagnostics could not be copied. Another program may be using the clipboard. Try again.");
    }

    private async Task OpenFolderAsync(string folder)
    {
        if (!await _services.Dialogs.OpenAsync(new Uri(folder)))
        {
            _services.Notices.Show($"The folder could not be opened. It is {folder}");
        }
    }
}
