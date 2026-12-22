using CommunityToolkit.Mvvm.ComponentModel;

namespace SoundNation.App.Editor;

/// <summary>
/// The text of a time that the user can type. A time counts as soon as it is one, and its text is made neat when the
/// user leaves the field.
/// </summary>
/// <param name="get">Gets the time in seconds.</param>
/// <param name="set">Sets it, and limits it to what is possible.</param>
internal sealed class TimeField(Func<double> get, Action<double> set) : ObservableObject
{
    private string? _text;
    private bool _isTyping;

    /// <summary>Gets or sets the text as it is in the field.</summary>
    public string? Text
    {
        get => _text;
        set
        {
            if (value == _text)
            {
                return;
            }

            _text = value;
            IsWrong = !TimeText.TryParse(value, out var seconds);
            if (!IsWrong)
            {
                _isTyping = true;
                set(seconds);
                _isTyping = false;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Gets a value indicating whether the text is not a time. The last one that was still counts then.</summary>
    public bool IsWrong { get; private set; }

    /// <summary>
    /// Shows the time as it is now, unless it has just come from the text.
    /// </summary>
    public void Refresh()
    {
        if (!_isTyping)
        {
            IsWrong = false;
            _text = TimeText.Format(get());
            OnPropertyChanged(nameof(Text));
        }
    }

    /// <summary>
    /// Shows what became of the text when the user leaves the field. What is not a time stays, to be corrected.
    /// </summary>
    public void Leave()
    {
        if (!IsWrong)
        {
            Refresh();
        }
    }
}
