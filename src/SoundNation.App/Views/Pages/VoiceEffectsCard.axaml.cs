using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The effects on the user's voice on the Microphone page.
/// </summary>
internal sealed partial class VoiceEffectsCard : UserControl
{
    public VoiceEffectsCard() => InitializeComponent();

    private static MenuItem Create(string text, Func<Task> action)
    {
        var item = new MenuItem { Header = text };

        // After the menu has closed and given back the focus.
        item.Click += (_, _) => Dispatcher.UIThread.Post(() => _ = action(), DispatcherPriority.Input);
        return item;
    }

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        var card = (VoiceEffectsCardViewModel)DataContext!;
        new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items = { Create(Texts.DeviceName_Rename, card.RenameAsync), Create(Texts.VoiceEffects_Delete, card.DeleteAsync) },
        }.ShowAt(MoreButton);
    }
}
