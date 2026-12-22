using Avalonia.Controls;
using Avalonia.Input;

namespace SoundNation.App.Views.Pages;

internal sealed partial class HotkeysPage : UserControl
{
    public HotkeysPage()
    {
        InitializeComponent();

        // The list gives the controls of rows that went out of view to other sounds, in any order. The Tab key
        // follows the order of the sounds, and leaves out what waits for its next use.
        SoundList.ElementPrepared += (_, e) => SetTabOrder(e.Element, e.Index);
        SoundList.ElementIndexChanged += (_, e) => SetTabOrder(e.Element, e.NewIndex);
        SoundList.ElementClearing += (_, e) => KeyboardNavigation.SetTabNavigation(e.Element, KeyboardNavigationMode.None);
    }

    private static void SetTabOrder(Control row, int index)
    {
        KeyboardNavigation.SetTabIndex(row, index);
        KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local);
    }
}
