using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SoundNation.App.Services;

/// <summary>
/// One short message at the bottom of the window that goes away by itself, such as "Airhorn is ready now".
/// For what the user should not miss, use the status strip or a dialog.
/// </summary>
/// <remarks>On the UI thread only.</remarks>
internal sealed partial class Notices : ObservableObject
{
    private readonly DispatcherTimer _timer = new();
    private Action? _action;

    public Notices() => _timer.Tick += (_, _) => Dismiss();

    /// <summary>Raised with what only a screen reader says.</summary>
    public event EventHandler<string>? Said;

    /// <summary>Gets the message, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Text { get; private set; }

    /// <summary>Gets the words on the message's button, or <see langword="null"/> for no button.</summary>
    [ObservableProperty]
    public partial string? ActionText { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether the message stays, because the user is in it with the keyboard.
    /// Afterwards it has its whole time again.
    /// </summary>
    public bool IsHeld
    {
        get;
        set
        {
            field = value;
            _timer.Stop();
            if (!value && Text is not null)
            {
                _timer.Start();
            }
        }
    }

    /// <summary>
    /// Shows a message in place of the one before it.
    /// </summary>
    /// <param name="text">One sentence.</param>
    /// <param name="actionText">The words on a button, if there is something to do.</param>
    /// <param name="action">What the button does.</param>
    public void Show(string text, string? actionText = null, Action? action = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        _action = action;
        ActionText = action is null ? null : actionText;
        Text = text;
        _timer.Stop();

        // Long enough to read it, and to reach the button with the keyboard.
        _timer.Interval = TimeSpan.FromSeconds(action is null ? 6 : 12);
        if (!IsHeld)
        {
            _timer.Start();
        }
    }

    /// <summary>
    /// Tells only those who use a screen reader, for what everybody else sees on the page by itself.
    /// </summary>
    /// <param name="text">One sentence.</param>
    public void Say(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Said?.Invoke(this, text);
    }

    /// <summary>
    /// Takes the message away.
    /// </summary>
    [RelayCommand]
    public void Dismiss()
    {
        _timer.Stop();
        _action = null;
        Text = null;
        ActionText = null;
    }

    [RelayCommand]
    private void Act()
    {
        var action = _action;
        Dismiss();
        action?.Invoke();
    }
}
