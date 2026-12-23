using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Automation.Peers;

namespace SoundNation.App.Controls;

/// <summary>
/// A slider that tells a screen reader its value as the user sees it beside it, such as "-48 dB".
/// </summary>
internal sealed class ValueSlider : Slider
{
    public static readonly StyledProperty<string?> ValueTextProperty = AvaloniaProperty.Register<ValueSlider, string?>(nameof(ValueText));

    /// <summary>Gets or sets the value in words.</summary>
    public string? ValueText
    {
        get => GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(Slider);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueTextProperty && ControlAutomationPeer.FromElement(this) is Peer peer)
        {
            peer.RaiseTextChanged(change.GetOldValue<string?>());
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ValueSlider owner) : SliderAutomationPeer(owner), IValueProvider
    {
        bool IValueProvider.IsReadOnly => !IsEnabled();

        string? IValueProvider.Value => Slider.ValueText;

        private ValueSlider Slider => (ValueSlider)Owner;

        void IValueProvider.SetValue(string? value)
        {
            EnsureEnabled();
            if (!double.TryParse(value, CultureInfo.CurrentCulture, out var number))
            {
                throw new ArgumentException("This is not a number.", nameof(value));
            }

            Slider.SetCurrentValue(ValueProperty, number);
        }

        public void RaiseTextChanged(string? before) =>
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, Slider.ValueText);
    }
}
