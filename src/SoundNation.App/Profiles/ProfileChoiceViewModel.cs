using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// The list that shows which profile is on and turns another one on. The Mixer page and the small mixer have it.
/// </summary>
/// <remarks>It follows the profiles only between <see cref="Open"/> and <see cref="Close"/>.</remarks>
internal sealed partial class ProfileChoiceViewModel : ViewModelBase
{
    private readonly ProfileControl _profiles;
    private bool _isRefreshing;

    public ProfileChoiceViewModel(ProfileControl profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        _profiles = profiles;
    }

    /// <summary>Gets "Everyday" and the profiles.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ProfileChoice> Choices { get; private set; } = [];

    /// <summary>Gets or sets the one that is on. The list sets <see langword="null"/> while its lines change.</summary>
    [ObservableProperty]
    public partial ProfileChoice? Chosen { get; set; }

    /// <summary>Gets a value indicating whether there is a profile. Without one, nothing is shown.</summary>
    [ObservableProperty]
    public partial bool HasProfiles { get; private set; }

    /// <summary>Gets why it is on although the user did not choose it, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Reason { get; private set; }

    /// <summary>
    /// Begins to follow the profiles.
    /// </summary>
    public void Open()
    {
        _profiles.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
    }

    /// <summary>
    /// Lets go of the profiles.
    /// </summary>
    public void Close() => _profiles.Changed -= OnChanged;

    partial void OnChosenChanged(ProfileChoice? value)
    {
        if (!_isRefreshing && value is not null)
        {
            _profiles.Choose(value.Id);
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        _isRefreshing = true;
        List<ProfileChoice> choices = [ProfileChoice.Of(null), .. _profiles.All.Select(ProfileChoice.Of)];
        if (!choices.SequenceEqual(Choices))
        {
            Choices = choices;
        }

        Chosen = choices.Find(choice => choice.Id == _profiles.Active?.Id);
        HasProfiles = choices.Count > 1;
        Reason = _profiles.IsOnForGame ? Texts.Profiles_ForGame : null;
        _isRefreshing = false;
    }
}

/// <summary>
/// One line of the list.
/// </summary>
/// <param name="Id">The profile's ID, or <see langword="null"/> for "Everyday".</param>
/// <param name="Name">What to show.</param>
internal sealed record ProfileChoice(string? Id, string Name)
{
    /// <param name="profile">The profile, or <see langword="null"/> for "Everyday".</param>
    public static ProfileChoice Of(ProfileSettings? profile) => new(profile?.Id, ProfileTexts.NameOf(profile));

    /// <inheritdoc/>
    public override string ToString() => Name;
}
