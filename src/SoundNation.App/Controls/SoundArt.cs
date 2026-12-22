using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SoundNation.App.Services;
using SoundNation.Core.Library;

namespace SoundNation.App.Controls;

/// <summary>
/// A sound's look: its picture, else its emoji, else the first letter of its name, on its colour.
/// </summary>
/// <remarks>One control that draws, not a tree of them, because a board shows many.</remarks>
internal sealed class SoundArt : Control
{
    public static readonly StyledProperty<Sound?> SoundProperty = AvaloniaProperty.Register<SoundArt, Sound?>(nameof(Sound));

    public static readonly StyledProperty<SoundPictures?> PicturesProperty =
        AvaloniaProperty.Register<SoundArt, SoundPictures?>(nameof(Pictures));

    public static readonly StyledProperty<bool> HasBackgroundProperty = AvaloniaProperty.Register<SoundArt, bool>(nameof(HasBackground), true);

    private const double Corner = 8;
    private const double Tint = 0.16;

    private Bitmap? _picture;

    static SoundArt()
    {
        AffectsRender<SoundArt>(SoundProperty, HasBackgroundProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<SoundArt>(false);
    }

    /// <summary>Gets or sets the sound.</summary>
    public Sound? Sound
    {
        get => GetValue(SoundProperty);
        set => SetValue(SoundProperty, value);
    }

    /// <summary>Gets or sets where pictures come from.</summary>
    public SoundPictures? Pictures
    {
        get => GetValue(PicturesProperty);
        set => SetValue(PicturesProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the sound's colour is drawn behind an emoji or letter.</summary>
    public bool HasBackground
    {
        get => GetValue(HasBackgroundProperty);
        set => SetValue(HasBackgroundProperty, value);
    }

    /// <summary>
    /// Gets the key of the theme's brush for a sound's colour, such as <c>SoundBlueBrush</c>.
    /// </summary>
    /// <param name="sound">The sound.</param>
    public static string BrushKeyOf(Sound sound) => SoundPalette.ColorOf(sound) switch
    {
        "yellow" => "SoundYellowBrush",
        "red" => "SoundRedBrush",
        "green" => "SoundGreenBrush",
        "pink" => "SoundPinkBrush",
        "purple" => "SoundPurpleBrush",
        "orange" => "SoundOrangeBrush",
        "teal" => "SoundTealBrush",
        _ => "SoundBlueBrush",
    };

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Sound is not { } sound || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var shape = new RoundedRect(bounds, Corner);
        if (_picture is { } picture)
        {
            // The middle of the picture, as large as it takes to fill the control.
            var size = picture.Size;
            var scale = Math.Max(bounds.Width / size.Width, bounds.Height / size.Height);
            using (context.PushClip(shape))
            using (context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
            {
                context.DrawImage(picture, bounds.CenterRect(new(size * scale)));
            }

            return;
        }

        var color = FindBrush(BrushKeyOf(sound));
        if (HasBackground)
        {
            using (context.PushOpacity(Tint))
            {
                context.DrawRectangle(color, null, shape);
            }
        }

        var hasEmoji = !string.IsNullOrEmpty(sound.Emoji);
        var text = new FormattedText(
            hasEmoji ? sound.Emoji! : FirstLetterOf(sound.Name),
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(hasEmoji ? new FontFamily("Segoe UI Emoji") : FontFamily.Default, weight: hasEmoji ? FontWeight.Normal : FontWeight.SemiBold),
            Math.Min(bounds.Width, bounds.Height) * (hasEmoji ? 0.6 : 0.5),
            color);
        context.DrawText(text, new((bounds.Width - text.Width) / 2, (bounds.Height - text.Height) / 2));
    }

    /// <summary>
    /// Gets the letter for a sound without a look of its own.
    /// </summary>
    internal static string FirstLetterOf(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? "?" : StringInfo.GetNextTextElement(trimmed).ToUpper(CultureInfo.CurrentCulture);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SoundProperty || change.Property == PicturesProperty)
        {
            _ = LoadPictureAsync();
        }
        else if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }

    private IBrush? FindBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var brush) ? brush as IBrush : null;

    private async Task LoadPictureAsync()
    {
        var image = Sound?.Image;
        var loading = image is null || Pictures is null ? null : Pictures.GetAsync(image);
        if (loading is not { IsCompleted: true })
        {
            // Not the picture of the sound before, when a list uses this control again.
            Show(null);
        }

        if (loading is not null)
        {
            var picture = await loading;
            if (Sound?.Image == image)
            {
                Show(picture);
            }
        }
    }

    private void Show(Bitmap? picture)
    {
        if (_picture != picture)
        {
            _picture = picture;
            InvalidateVisual();
        }
    }
}
