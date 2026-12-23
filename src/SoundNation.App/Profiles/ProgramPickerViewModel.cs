using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// The programs to choose from for a profile: those that have a window now, and a file the user names.
/// </summary>
internal sealed partial class ProgramPickerViewModel : ViewModelBase
{
    // These run as long as Windows or SoundNation does, so a profile of theirs would never end.
    private static readonly HashSet<string> AlwaysRunning = ["applicationframehost.exe", "explorer.exe", "soundnation.exe"];

    private readonly AppServices _services;
    private readonly ProgramIcons _icons;
    private readonly string? _profile;

    /// <param name="services">The app's services.</param>
    /// <param name="icons">Reads the programs' icons.</param>
    /// <param name="profile">The ID of the profile that gets the program, or <see langword="null"/> for a new one.</param>
    public ProgramPickerViewModel(AppServices services, ProgramIcons icons, string? profile)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(icons);
        (_services, _icons, _profile) = (services, icons, profile);
    }

    /// <summary>Gets a value indicating whether the program is for a new profile.</summary>
    public bool IsForNew => _profile is null;

    /// <summary>Gets the programs, the likely games first.</summary>
    public ObservableCollection<ProgramRow> Programs { get; } = [];

    public bool HasPrograms => Programs.Count > 0;

    /// <summary>Gets or sets the chosen one.</summary>
    [ObservableProperty]
    public partial ProgramRow? Chosen { get; set; }

    /// <summary>Gets what there is to say about the list, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; } = Texts.Profiles_Searching;

    /// <summary>Gets or sets why a file cannot be used, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Problem { get; set; }

    /// <summary>
    /// Tells whether a program can turn a profile on.
    /// </summary>
    /// <param name="key">Its key; see <see cref="ProfileSettings.Programs"/>.</param>
    public static bool CanHaveProfile(string key) => key != MixerApp.SystemSoundsKey && !AlwaysRunning.Contains(key);

    /// <summary>
    /// Looks for the programs in the background, and shows them.
    /// </summary>
    public async Task FindAsync()
    {
        foreach (var program in await Task.Run(_services.FindPrograms))
        {
            // One that the profile has already is no choice.
            if (CanHaveProfile(program.Key) && !IsOwn(program.Key) && !Programs.Any(row => row.Key == program.Key))
            {
                Programs.Add(CreateRow(program.Key, program.Name, program.Path));
            }
        }

        OnPropertyChanged(nameof(HasPrograms));
        Message = HasPrograms ? null : Texts.Profiles_NoPrograms;
    }

    /// <summary>
    /// Puts a program first in the list and chooses it, or says why that cannot be.
    /// </summary>
    /// <param name="path">The path of its file.</param>
    public async Task UseFileAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        Problem = null;
        if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            Problem = Texts.Profiles_NotAProgram;
            return;
        }

        // The file can be on a drive that takes its time.
        var (key, main, name) = await Task.Run(() =>
        {
            var (key, main) = AppSorting.Identify(path, File.Exists);
            return (key, main, ProgramName.Of(main));
        });
        if (!CanHaveProfile(key))
        {
            Problem = Texts.Profiles_AlwaysRuns.With(name);
            return;
        }

        if (IsOwn(key))
        {
            Problem = Texts.Profiles_HasAlready;
            return;
        }

        var row = Programs.FirstOrDefault(row => row.Key == key);
        if (row is null)
        {
            row = CreateRow(key, name, main);
            Programs.Insert(0, row);
            OnPropertyChanged(nameof(HasPrograms));
            Message = Message == Texts.Profiles_NoPrograms ? null : Message;
        }

        Chosen = row;
    }

    private ProfileSettings? FindOwner(string key) => _services.Settings.Current.Profiles.FindByProgram(key);

    private bool IsOwn(string key) => FindOwner(key) is { } owner && owner.Id == _profile;

    private ProgramRow CreateRow(string key, string name, string? path) => new(key, name, path, _icons)
    {
        Note = FindOwner(key) is { } owner ? Texts.Profiles_MovesFrom.With(ProfileTexts.NameOf(owner)) : null,
    };
}
