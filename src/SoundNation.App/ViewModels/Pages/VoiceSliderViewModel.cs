using SoundNation.Core.Localization;
using SoundNation.Core.Voice;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One slider of the effects on the voice. It goes in whole steps of what it shows: percent or dB.
/// </summary>
/// <param name="card">The card it is on, which has the values.</param>
/// <param name="read">Gets the value.</param>
/// <param name="write">Sets the value.</param>
/// <param name="format">The text for the value with its unit.</param>
internal sealed class VoiceSliderViewModel(VoiceEffectsCardViewModel card, Func<VoiceEffects, double> read, Func<VoiceEffects, double, VoiceEffects> write, string format)
    : ViewModelBase
{
    /// <summary>Gets the name beside it.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the name for a screen reader, which also says of which effect it is.</summary>
    public string FullName
    {
        get => field ?? Name;
        init;
    }

    public required double Minimum { get; init; }

    public required double Maximum { get; init; }

    /// <summary>Gets how far an arrow key moves it.</summary>
    public required double Step { get; init; }

    /// <summary>Gets how far Page Up and Page Down move it.</summary>
    public required double LargeStep { get; init; }

    /// <summary>Gets how much it shows for a value of 1: 100 for percent.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>Gets or sets the value: percent or dB.</summary>
    public double Value
    {
        get => read(card.Effects) * Scale;
        set
        {
            // The slider also writes back what it was just told to show.
            if (Math.Round(value) is var step && step >= Minimum && step <= Maximum && step != Math.Round(Value))
            {
                card.Move(write(card.Effects, step / Scale));
            }
        }
    }

    /// <summary>Gets the value with its unit.</summary>
    public string Text => format.With(Math.Round(Value));

    /// <summary>
    /// Shows what is so now.
    /// </summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Text));
    }
}
