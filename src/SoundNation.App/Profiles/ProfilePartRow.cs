using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Profiles;

/// <summary>
/// The switch for one part that a profile can keep for itself.
/// </summary>
/// <param name="part">The part.</param>
/// <param name="name">Its name.</param>
/// <param name="hint">What it is, and what it is not.</param>
/// <param name="change">Called when the user switches it.</param>
internal sealed class ProfilePartRow(ProfilePart part, string name, string hint, Action<ProfilePart, bool> change) : ObservableObject
{
    private bool _isOwn;

    public string Name => name;

    public string Hint => hint;

    /// <summary>Gets or sets a value indicating whether the profile keeps it for itself.</summary>
    public bool IsOwn
    {
        get => _isOwn;
        set
        {
            if (SetProperty(ref _isOwn, value))
            {
                change(part, value);
            }
        }
    }

    /// <summary>
    /// Shows how it is in a profile.
    /// </summary>
    public void Refresh(ProfileSettings profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        SetProperty(ref _isOwn, profile.Keeps(part), nameof(IsOwn));
    }
}
