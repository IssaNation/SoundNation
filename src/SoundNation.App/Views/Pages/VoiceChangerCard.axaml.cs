using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The voice changer on the Microphone page.
/// </summary>
internal sealed partial class VoiceChangerCard : UserControl
{
    public VoiceChangerCard() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // At first it can be that of the page.
        (DataContext as VoiceChangerCardViewModel)?.Pick = PickAsync;
    }

    private static MenuItem Create(string text, Func<Task> action)
    {
        var item = new MenuItem { Header = text };

        // After the menu has closed and given back the focus.
        item.Click += (_, _) => Dispatcher.UIThread.Post(() => _ = action(), DispatcherPriority.Input);
        return item;
    }

    private async Task<string?> PickAsync(VoicePick pick)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return null;
        }

        IReadOnlyList<IStorageItem> picked = pick == VoicePick.Voice
            ? await storage.OpenFilePickerAsync(new()
            {
                Title = Texts.VoiceChanger_PickFile,
                FileTypeFilter = [new(Texts.VoiceChanger_VoiceFiles) { Patterns = ["*.pth"] }],
            })
            : await storage.OpenFolderPickerAsync(new()
            {
                Title = pick switch
                {
                    VoicePick.Engine => Texts.VoiceChanger_PickEngine,
                    VoicePick.Place => Texts.Engine_PickPlace,
                    _ => Texts.VoiceChanger_PickFolder,
                },
            });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        var card = (VoiceChangerCardViewModel)DataContext!;
        new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items = { Create(Texts.VoiceChanger_Rename, card.RenameAsync), Create(Texts.VoiceChanger_Delete, card.DeleteAsync) },
        }.ShowAt(VoiceMoreButton);
    }
}
