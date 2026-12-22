using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using FluentAvalonia.Styling;

namespace SoundNation.App.Themes;

/// <summary>
/// Harbor's values for the colours that FluentAvalonia makes its brushes of.
/// </summary>
/// <remarks>
/// FluentAvalonia's brushes, and the hundreds of names its controls use for them, look each other up inside
/// its own dictionaries, so the same key in the app's resources does not reach them. They do so when they are
/// first used. Putting the values into those dictionaries before that changes every control at once, without
/// a style for each. A test compares the brushes with the values here, in case a later version works differently.
/// </remarks>
internal sealed partial class FluentColors : ResourceDictionary
{
    public FluentColors() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// Puts the values into the theme. Call it before anything is drawn.
    /// </summary>
    /// <param name="theme">The app's theme.</param>
    public void ApplyTo(FluentAvaloniaTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        var targets = theme.Resources.MergedDictionaries
            .Select(provider => provider is ResourceInclude include ? include.Loaded : provider as IResourceDictionary)
            .OfType<IResourceDictionary>()
            .ToList();
        foreach (var (variant, values) in ThemeDictionaries)
        {
            foreach (var (key, value) in (IResourceDictionary)values)
            {
                foreach (var target in targets)
                {
                    if (target.ThemeDictionaries.TryGetValue(variant, out var provider)
                        && provider is IResourceDictionary dictionary
                        && dictionary.ContainsKey(key))
                    {
                        dictionary[key] = value;
                    }
                }
            }
        }
    }
}
