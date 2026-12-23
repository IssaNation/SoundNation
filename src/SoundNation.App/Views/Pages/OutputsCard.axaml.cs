using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The user's outputs on the Devices page.
/// </summary>
internal sealed partial class OutputsCard : UserControl
{
    public OutputsCard() => InitializeComponent();

    private OutputsCardViewModel Card => (OutputsCardViewModel)DataContext!;

    // An underscore in a name would mark a letter to press.
    private static string Escape(string name) => name.Replace("_", "__", StringComparison.Ordinal);

    private static MenuItem Create(string text, Action action, bool isPossible = true)
    {
        var item = new MenuItem { Header = text, IsEnabled = isPossible };

        // After the menu has closed and given back the focus.
        item.Click += (_, _) => Dispatcher.UIThread.Post(action, DispatcherPriority.Input);
        return item;
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var device in Card.More)
        {
            menu.Items.Add(Create(Escape(Card.NameOf(device)), () => Card.Add(device)));
        }

        menu.ShowAt(AddOutputButton);
    }

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        if (button.DataContext is not OutputRow row)
        {
            return;
        }

        var index = Card.Rows.IndexOf(row);
        new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items =
            {
                Create(Texts.Outputs_MoveUp, () => Move(row, -1), index > 0),
                Create(Texts.Outputs_MoveDown, () => Move(row, 1), index < Card.Rows.Count - 1),
                new Separator(),
                Create(Texts.DeviceName_Rename, () => _ = Card.RenameAsync(row)),
                Create(Texts.Outputs_Remove, () => Card.Remove(row)),
            },
        }.ShowAt(button);
    }

    // The focus goes with the row.
    private void Move(OutputRow row, int step)
    {
        Card.Move(row, step);
        UpdateLayout();
        Rows.GetVisualDescendants().OfType<Button>().LastOrDefault(button => button.DataContext == row)?.Focus(NavigationMethod.Tab);
    }
}
