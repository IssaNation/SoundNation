namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One slider for the voice: of its effects or of the voice changer. It goes in whole steps of what it shows: percent, dB or semitones.
/// </summary>
/// <param name="read">Gets the value.</param>
/// <param name="write">Sets the value.</param>
/// <param name="describe">Gets the text for a value that is shown, with its unit.</param>
internal sealed class VoiceSliderViewModel(Func<double> read, Action<double> write, Func<double, string> describe) : ViewModelBase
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

    /// <summary>Gets how much room the value has at least, so that the slider does not grow and shrink while it moves.</summary>
    public double TextWidth { get; init; } = 84;

    /// <summary>Gets or sets the value as it is shown.</summary>
    public double Value
    {
        get => read() * Scale;
        set
        {
            // The slider also writes back what it was just told to show.
            if (Math.Round(value) is var step && step >= Minimum && step <= Maximum && step != Math.Round(Value))
            {
                write(step / Scale);
            }
        }
    }

    /// <summary>Gets the value with its unit.</summary>
    public string Text => describe(Math.Round(Value));

    /// <summary>
    /// Shows what is so now.
    /// </summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Text));
    }
}
