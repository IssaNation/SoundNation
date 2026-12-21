using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.LogicalTree;
using FluentAvalonia.UI.Controls;

namespace SoundNation.App.Views;

/// <summary>
/// Exposes a <see cref="NavigationItem"/> to UI Automation as a list item whose Select selects it
/// in its navigation view, which switches the page exactly as a click or Enter does.
/// </summary>
/// <remarks>
/// Re-implements <see cref="ISelectionItemProvider"/> to replace only Select; the rest (IsSelected,
/// the selection container, adding to and removing from the selection) comes from the base peer.
/// </remarks>
internal sealed class NavigationItemAutomationPeer : ListItemAutomationPeer, ISelectionItemProvider
{
    public NavigationItemAutomationPeer(NavigationItem owner)
        : base(owner)
    {
    }

    void ISelectionItemProvider.Select()
    {
        EnsureEnabled();

        if (Owner.FindLogicalAncestorOfType<FANavigationView>() is { } navigationView)
        {
            navigationView.SelectedItem = Owner;
        }
    }
}
