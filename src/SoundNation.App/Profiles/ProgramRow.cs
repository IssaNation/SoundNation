using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// A program in a list: one of a profile, or one to choose.
/// </summary>
internal sealed partial class ProgramRow : ObservableObject
{
    /// <param name="key">What a profile knows it by.</param>
    /// <param name="name">Its name, or <see langword="null"/> if only its file is known.</param>
    /// <param name="path">Where it is, if that is known.</param>
    /// <param name="icons">Reads its icon.</param>
    public ProgramRow(string key, string? name, string? path, ProgramIcons icons)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(icons);

        (Key, Name, Path) = (key, name ?? key, path);
        if (path is not null)
        {
            _ = LoadIconAsync(icons, path);
        }
    }

    /// <summary>Gets what a profile knows it by: the name of its file.</summary>
    public string Key { get; }

    /// <summary>Gets its name for the user.</summary>
    public string Name { get; }

    public string? Path { get; }

    /// <summary>Gets what else to say about it, or <see langword="null"/>: which profile it belongs to now.</summary>
    public string? Note { get; init; }

    /// <summary>Gets the name of the button that takes it out of a profile.</summary>
    public string RemoveName => Texts.Profiles_RemoveGame.With(Name);

    /// <summary>Gets its icon, or <see langword="null"/> while there is none.</summary>
    [ObservableProperty]
    public partial Bitmap? Icon { get; private set; }

    /// <summary>
    /// Gets it as a profile takes it.
    /// </summary>
    public RunningProgram ToProgram() => new(Key, Name, Path, IsLikelyGame: true);

    /// <inheritdoc/>
    public override string ToString() => Name;

    private async Task LoadIconAsync(ProgramIcons icons, string path) => Icon = await icons.GetAsync(path);
}
