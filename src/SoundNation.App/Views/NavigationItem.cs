using Avalonia.Automation.Peers;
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
/// </remarks>
internal sealed class NavigationItem : FANavigationViewItem
{
    // Use FluentAvalonia's control theme for FANavigationViewItem.
    protected override Type StyleKeyOverride => typeof(FANavigationViewItem);

    protected override AutomationPeer OnCreateAutomationPeer() => new NavigationItemAutomationPeer(this);
}
