using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

internal sealed partial class MicrophonePage : UserControl
{
    public MicrophonePage()
    {
        InitializeComponent();

        // Whatever the button made of the click, it shows what is so: a mute may have ended "Only for me" and unmuted nothing.
        MuteButton.Click += (_, _) => MuteButton.SetCurrentValue(ToggleButton.IsCheckedProperty, (DataContext as MicrophonePageViewModel)?.IsMuted);
    }
}
