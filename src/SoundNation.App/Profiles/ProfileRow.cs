using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// One line of the list on the Profiles page: "Everyday" or a profile.
/// </summary>
/// <param name="id">The profile's ID, or <see langword="null"/> for "Everyday".</param>
internal sealed partial class ProfileRow(string? id) : ObservableObject
{
    private string? _iconPath;

    public string? Id => id;

    public bool IsEveryday => id is null;

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>Gets the names of its games, or what is in place of them.</summary>
    [ObservableProperty]
    public partial string About { get; private set; } = "";

    /// <summary>Gets that it is on now, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? StateText { get; private set; }

    /// <summary>Gets the icon of its first game, or <see langword="null"/> while there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsGameSymbol))]
    public partial Bitmap? Icon { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsGameSymbol), nameof(NeedsPlainSymbol))]
    public partial bool HasGames { get; private set; }

    /// <summary>Gets a value indicating whether a symbol is in place of the game's icon.</summary>
    public bool NeedsGameSymbol => HasGames && Icon is null;

    /// <summary>Gets a value indicating whether it has the symbol of a profile that no game turns on.</summary>
    public bool NeedsPlainSymbol => !IsEveryday && !HasGames;

    /// <summary>
    /// Shows how it is now.
    /// </summary>
    /// <param name="profile">The profile, or <see langword="null"/> for "Everyday".</param>
    /// <param name="games">Its games.</param>
    /// <param name="isOn">Whether it is on.</param>
    /// <param name="icons">Reads the icons.</param>
    public void Refresh(ProfileSettings? profile, IReadOnlyList<ProgramRow> games, bool isOn, ProgramIcons icons)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(icons);

        Name = ProfileTexts.NameOf(profile);
        HasGames = games.Count > 0;
        About = IsEveryday ? Texts.Profiles_EverydayWhen : HasGames ? string.Join(", ", games.Select(game => game.Name)) : Texts.Profiles_NoGame;
        StateText = isOn ? Texts.Profiles_OnNow : null;
        var path = games.Select(game => game.Path).FirstOrDefault(path => path is not null);
        if (path != _iconPath)
        {
            (_iconPath, Icon) = (path, null);
            if (path is not null)
            {
                _ = LoadIconAsync(icons, path);
            }
        }
    }

    /// <inheritdoc/>
    public override string ToString() => Name;

    private async Task LoadIconAsync(ProgramIcons icons, string path)
    {
        var icon = await icons.GetAsync(path);
        if (path == _iconPath)
        {
            Icon = icon;
        }
    }
}
