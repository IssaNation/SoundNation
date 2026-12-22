using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using SoundNation.Core.Localization;

namespace SoundNation.App.Controls;

/// <summary>
/// A name, a slider for a level with a meter under it, and the level in percent.
/// </summary>
/// <remarks>
/// The slider works in whole percent, which is also what a screen reader says, while <see cref="Level"/> is
/// linear as in the engine. A level above <see cref="Maximum"/> shows at the end of the slider and stays as
/// it is until the user moves it.
/// </remarks>
[TemplatePart(SliderPart, typeof(Slider))]
[PseudoClasses(MutedClass)]
internal sealed class LevelSlider : TemplatedControl
{
    public static readonly StyledProperty<string?> HeaderProperty = AvaloniaProperty.Register<LevelSlider, string?>(nameof(Header));

    public static readonly StyledProperty<double> HeaderWidthProperty =
        AvaloniaProperty.Register<LevelSlider, double>(nameof(HeaderWidth), 56);

    public static readonly StyledProperty<double> LevelProperty =
        AvaloniaProperty.Register<LevelSlider, double>(nameof(Level), 1, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<LevelSlider, double>(nameof(Maximum), 1);

    public static readonly StyledProperty<double> PeakProperty = AvaloniaProperty.Register<LevelSlider, double>(nameof(Peak));

    public static readonly StyledProperty<bool> HasMeterProperty = AvaloniaProperty.Register<LevelSlider, bool>(nameof(HasMeter), true);

    public static readonly StyledProperty<bool> IsMutedProperty = AvaloniaProperty.Register<LevelSlider, bool>(nameof(IsMuted));

    public static readonly StyledProperty<bool> IsPeakHeardProperty = AvaloniaProperty.Register<LevelSlider, bool>(nameof(IsPeakHeard));

    public static readonly DirectProperty<LevelSlider, string> LevelTextProperty =
        AvaloniaProperty.RegisterDirect<LevelSlider, string>(nameof(LevelText), slider => slider.LevelText);

    public static readonly DirectProperty<LevelSlider, double> MeterPeakProperty =
        AvaloniaProperty.RegisterDirect<LevelSlider, double>(nameof(MeterPeak), slider => slider.MeterPeak);

    private const string SliderPart = "PART_Slider";
    private const string MutedClass = ":muted";

    private Slider? _slider;
    private bool _isShowing;

    static LevelSlider() => FocusableProperty.OverrideDefaultValue<LevelSlider>(false);

    /// <summary>Gets or sets the name, which is also the slider's accessible name.</summary>
    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets the room for the name, so that sliders above each other line up.</summary>
    public double HeaderWidth
    {
        get => GetValue(HeaderWidthProperty);
        set => SetValue(HeaderWidthProperty, value);
    }

    /// <summary>Gets or sets the linear level. 1 is unity, 100 %.</summary>
    public double Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>Gets or sets the level at the right end: 1, or 2 for a level that can also amplify.</summary>
    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Gets or sets what the meter shows; see <see cref="PeakBar.Peak"/>.</summary>
    public double Peak
    {
        get => GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether there is a meter.</summary>
    public bool HasMeter
    {
        get => GetValue(HasMeterProperty);
        set => SetValue(HasMeterProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether this is muted. The slider keeps its level and can be moved.
    /// </summary>
    public bool IsMuted
    {
        get => GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Peak"/> is what is heard in the end. Then the meter shows it also while this is
    /// muted, since something can go on all the same.
    /// </summary>
    public bool IsPeakHeard
    {
        get => GetValue(IsPeakHeardProperty);
        set => SetValue(IsPeakHeardProperty, value);
    }

    /// <summary>Gets the level in words.</summary>
    public string LevelText
    {
        get;
        private set => SetAndRaise(LevelTextProperty, ref field, value);
    } = Texts.Level_Percent.With(100);

    /// <summary>Gets what the meter shows: nothing while this is muted, unless <see cref="IsPeakHeard"/>.</summary>
    public double MeterPeak
    {
        get;
        private set => SetAndRaise(MeterPeakProperty, ref field, value);
    }

    /// <inheritdoc/>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _slider?.ValueChanged -= OnSliderValueChanged;
        _slider = e.NameScope.Find<Slider>(SliderPart);
        ShowLevel();
        _slider?.ValueChanged += OnSliderValueChanged;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LevelProperty || change.Property == MaximumProperty || change.Property == IsMutedProperty)
        {
            PseudoClasses.Set(MutedClass, IsMuted);
            LevelText = IsMuted ? Texts.Level_Muted : Texts.Level_Percent.With(Math.Round(Level * 100));
            ShowLevel();
        }

        if (change.Property == PeakProperty || change.Property == IsMutedProperty || change.Property == IsPeakHeardProperty)
        {
            MeterPeak = IsMuted && !IsPeakHeard ? 0 : Peak;
        }
    }

    private void ShowLevel()
    {
        if (_slider is null)
        {
            return;
        }

        _isShowing = true;
        _slider.Maximum = Maximum * 100;
        _slider.Value = Math.Round(Level * 100);
        _isShowing = false;
    }

    private void OnSliderValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isShowing)
        {
            SetCurrentValue(LevelProperty, Math.Round(e.NewValue) / 100);
        }
    }
}
