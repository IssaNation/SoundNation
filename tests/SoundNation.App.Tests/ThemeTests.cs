using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using FluentAvalonia.Styling;
using SoundNation.App.Controls;
using SoundNation.App.Themes;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

public sealed class ThemeTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void FluentAvaloniasBrushesHaveHarborsColours(bool isDark)
    {
        var variant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        var colors = (IResourceDictionary)new FluentColors().ThemeDictionaries[isDark ? ThemeVariant.Dark : ThemeVariant.Default];
        var compared = 0;

        foreach (var (key, value) in colors)
        {
            // Each colour has a brush with its name. One has not: it is a colour to fade to.
            if (value is Color color && Application.Current!.TryGetResource(key + "Brush", variant, out var brush))
            {
                Assert.True(color == Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color, $"{key} is not {color}.");
                compared++;
            }
        }

        Assert.True(compared > 30);
    }

    [AvaloniaTheory]
    [InlineData(true, "#84C6FF")]
    [InlineData(false, "#0068AC")]
    public void TheAccentIsHarborsAndNotWindows(bool isDark, string expected)
    {
        var variant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;

        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush", "SliderTrackValueFill" })
        {
            Assert.True(Application.Current!.TryGetResource(key, variant, out var brush));
            Assert.Equal(Color.Parse(expected), Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color);
        }
    }

    [AvaloniaFact]
    public void EveryBrushOfTheAppIsInEveryTheme()
    {
        string[] brushes =
        [
            "MeterTrackBrush", "MeterSignalBrush", "MeterHighBrush", "MeterClippingBrush",
            .. SoundPalette.Names.Select(name => SoundArt.BrushKeyOf(new() { Color = name })),
        ];
        Assert.Equal(4 + SoundPalette.Names.Length, brushes.Distinct().Count());

        foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light, FluentAvaloniaTheme.HighContrastTheme })
        {
            foreach (var key in brushes)
            {
                Assert.True(Application.Current!.TryGetResource(key, variant, out var brush), $"{key} is missing in {variant}.");
                Assert.IsAssignableFrom<IBrush>(brush);
            }
        }
    }

    [AvaloniaFact]
    public void TheContrastThemeKeepsTheSystemsColours()
    {
        Assert.True(Application.Current!.TryGetResource("SystemColorWindowTextColor", FluentAvaloniaTheme.HighContrastTheme, out var expected));
        Assert.True(Application.Current.TryGetResource("TextFillColorPrimaryBrush", FluentAvaloniaTheme.HighContrastTheme, out var brush));

        Assert.Equal(expected, Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color);
    }
}
