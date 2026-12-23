using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SoundNation.App.Profiles;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The page for the profiles.
/// </summary>
internal sealed partial class ProfilesPage : UserControl
{
    public ProfilesPage() => InitializeComponent();

    private ProfilesPageViewModel Page => (ProfilesPageViewModel)DataContext!;

    /// <inheritdoc/>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        // What made a profile on the Mixer page has gone together with that page, and the focus with it.
        if (TopLevel.GetTopLevel(this) is { FocusManager: { } focus } && focus.GetFocusedElement() is null or TopLevel)
        {
            FocusSelected();
        }
    }

    private static MenuItem CreateItem(string text, Func<Task> action)
    {
        var item = new MenuItem { Header = text };

        // After the menu has closed and given back the focus.
        item.Click += (_, _) => Dispatcher.UIThread.Post(() => _ = action(), DispatcherPriority.Input);
        return item;
    }

    private async void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (await Page.CreateAsync())
        {
            FocusSelected();
        }
    }

    private void OnMoreClick(object? sender, RoutedEventArgs e) => new MenuFlyout
    {
        Placement = PlacementMode.BottomEdgeAlignedRight,
        Items = { CreateItem(Texts.DeviceName_Rename, Page.RenameAsync), CreateItem(Texts.Common_Delete, DeleteAsync) },
    }.ShowAt(MoreButton);

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is StyledElement { DataContext: ProgramRow game })
        {
            // The button goes away together with its row.
            AddGameButton.Focus(NavigationMethod.Tab);
            Page.RemoveGame(game);
        }
    }

    private async Task DeleteAsync()
    {
        if (await Page.DeleteAsync())
        {
            FocusSelected();
        }
    }

    private void FocusSelected()
    {
        UpdateLayout();
        if (Page is { IsEmpty: false, Selected: { } selected })
        {
            ProfileList.ScrollIntoView(selected);
            ProfileList.ContainerFromItem(selected)?.Focus(NavigationMethod.Tab);
        }
        else
        {
            NewProfileButton.Focus(NavigationMethod.Tab);
        }
    }
}
