using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;

namespace SoundNation.App.Views;

/// <summary>
/// A navigation view item that screen readers and other UI Automation clients can select.
/// It looks and behaves exactly like <see cref="FANavigationViewItem"/>.
/// </summary>
/// <remarks>
/// FluentAvalonia's item uses Avalonia's list item automation peer, whose Select only acts when the
/// item's parent is a SelectingItemsControl. A navigation view hosts its items in a repeater
/// instead, so UI Automation's SelectionItem.Select did nothing and the page did not change.
/// The repeater does not know either which item is selected, so Tab always stopped at the first one.
/// </remarks>
internal sealed class NavigationItem : FANavigationViewItem
{
    // Use FluentAvalonia's control theme for FANavigationViewItem.
    protected override Type StyleKeyOverride => typeof(FANavigationViewItem);

    protected override AutomationPeer OnCreateAutomationPeer() => new NavigationItemAutomationPeer(this);

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateTabStop();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty)
        {
            UpdateTabStop();
        }
    }

    // Tab goes to the page that shows, and the arrows go on from there.
    private void UpdateTabStop()
    {
        if (this.GetVisualParent() is InputElement list && (IsSelected || KeyboardNavigation.GetTabOnceActiveElement(list) == this))
        {
            KeyboardNavigation.SetTabOnceActiveElement(list, IsSelected ? this : null);
        }
    }
}
