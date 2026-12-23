using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// What an app in the mixer opens: its level, what Windows has for it, and the channel it is in.
/// </summary>
internal sealed partial class MixerAppCard : UserControl
{
    public MixerAppCard() => InitializeComponent();

    /// <summary>
    /// Raised when a channel was chosen, also the one the app is in, with how the focus moves on: visibly for a user of the
    /// keyboard.
    /// </summary>
    public event Action<MixerChannel, NavigationMethod>? ChannelChosen;

    /// <summary>
    /// Raised when the user wants a profile for the app.
    /// </summary>
    public event Action? ProfileWanted;

    /// <inheritdoc/>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        foreach (var button in ChannelButtons.Children.OfType<ToggleButton>())
        {
            button.IsChecked = DataContext is MixerAppViewModel app && button.Tag is MixerChannel channel && channel == app.App.Channel;
        }
    }

    // When the list closes, the focus can go to the page below, and then Escape does not close the card.
    private void OnDevicesClosed(object? sender, EventArgs e)
    {
        if (!IsKeyboardFocusWithin)
        {
            DeviceBox.Focus();
        }
    }

    private void OnMakeProfileClick(object? sender, RoutedEventArgs e) => ProfileWanted?.Invoke();

    private void OnChannelClick(object? sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender!;
        ChannelChosen?.Invoke((MixerChannel)button.Tag!, button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer);
    }
}
