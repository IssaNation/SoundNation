using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace SoundNation.App.Editor;

/// <summary>
/// Shows a <see cref="TrimHandle"/> to screen readers as a slider whose value is read as a time.
/// </summary>
internal sealed class TrimHandleAutomationPeer(TrimHandle owner) : ControlAutomationPeer(owner), IRangeValueProvider, IValueProvider
{
    public bool IsReadOnly => !IsEnabled();

    public double Minimum => Handle.Minimum;

    public double Maximum => Handle.Maximum;

    public double Value => Handle.Value;

    public double SmallChange => 0.01;

    public double LargeChange => 1;

    string? IValueProvider.Value => TimeText.Format(Value);

    private TrimHandle Handle => (TrimHandle)Owner;

    public void SetValue(double value)
    {
        EnsureEnabled();
        Handle.MoveTo(value);
    }

    void IValueProvider.SetValue(string? value)
    {
        EnsureEnabled();
        if (!TimeText.TryParse(value, out var seconds))
        {
            throw new ArgumentException("This is not a time.", nameof(value));
        }

        Handle.MoveTo(seconds);
    }

    /// <summary>
    /// Tells screen readers that the value changed.
    /// </summary>
    /// <param name="before">The value until now.</param>
    public void RaiseValueChanged(double before)
    {
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, before, Value);
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, TimeText.Format(before), TimeText.Format(Value));
    }

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    /// <inheritdoc/>
    protected override string GetClassNameCore() => "Slider";
}
