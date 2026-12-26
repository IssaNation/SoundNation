using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;

namespace SoundNation.App.Views;

/// <summary>
/// Keeps the keyboard focus in the window. When the control that has it is hidden, disabled or taken away, Avalonia
/// leaves nothing with the focus, and Tab would start over at the top. This gives it to what is nearest instead.
/// </summary>
/// <remarks>
/// A page or a list that knows better sets the focus itself. That comes first: this only acts when nothing has the
/// focus once everything else is done.
/// </remarks>
internal sealed class FocusKeeper
{
    // Enough to go back over a message and a dialog.
    private const int MaxHistory = 8;

    private readonly Window _window;

    // The controls that had the focus, the newest last. Weak, because a closed editor can hold a whole sound.
    private readonly List<WeakReference<Control>> _history = [];

    // What the newest one is in, from the inside, up to the part of the window it belongs to.
    private readonly List<Control> _parents = [];

    private NavigationMethod _method;

    private Control? Newest => _history.Count > 0 ? TargetOf(_history[^1]) : null;

    /// <param name="window">The window to look after.</param>
    public FocusKeeper(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        _window = window;
        window.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// Moves the focus to the first control in a part of the window.
    /// </summary>
    /// <returns>Whether there is one.</returns>
    public static bool FocusFirstIn(Visual part, NavigationMethod method = NavigationMethod.Tab) =>
        part.GetVisualDescendants().OfType<Control>().FirstOrDefault(IsGoal)?.Focus(method) == true;

    /// <summary>
    /// Tells whether a dialog is open, or a key was pressed in a menu or a list that opened over the window. The keys
    /// that go to another part of the window do nothing then.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="source">Where the key was pressed.</param>
    public static bool IsCovered(TopLevel window, object? source) =>
        source is not Visual visual
        || TopLevel.GetTopLevel(visual) != window
        || visual.FindAncestorOfType<OverlayPopupHost>() is not null
        || window.GetVisualDescendants().OfType<FAContentDialog>().Any();

    // The parts of the window that come and go, or that a user would think of as one thing.
    private static bool IsPart(Control control) =>
        IsPage(control) || control is FAContentDialog || control.Classes.Contains("Strip") || control.Classes.Contains("Notice");

    private static Control? TargetOf(WeakReference<Control> entry) => entry.TryGetTarget(out var control) ? control : null;

    private static bool CanStop(Control control) =>
        control is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && control.IsAttachedToVisualTree() && KeyboardNavigation.GetIsTabStop(control);

    // Nobody wants to go on at an explanation. Tab stops there.
    private static bool IsGoal(Control control) => control is not HelpMark && CanStop(control);

    private static bool IsPage(Visual visual) => AutomationProperties.GetLandmarkType(visual) == AutomationLandmarkType.Main;

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        // A menu can be a window of its own, and it gives the focus back itself.
        if (e.Source is not Control control || TopLevel.GetTopLevel(control) != _window)
        {
            return;
        }

        if (Newest is { } before)
        {
            before.LostFocus -= OnLostFocus;
        }

        _history.RemoveAll(entry => !entry.TryGetTarget(out var other) || other == control);
        _history.Add(new(control));
        if (_history.Count > MaxHistory)
        {
            _history.RemoveAt(0);
        }

        _method = e.NavigationMethod;
        _parents.Clear();
        foreach (var parent in control.GetVisualAncestors().OfType<Control>())
        {
            _parents.Add(parent);
            if (IsPart(parent))
            {
                break;
            }
        }

        control.LostFocus += OnLostFocus;
    }

    private void OnLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NewFocusedElement is null && sender is Control control)
        {
            var place = control.TranslatePoint(default, _window);
            Dispatcher.UIThread.Post(() => Restore(control, place), DispatcherPriority.Background);
        }
    }

    private void Restore(Control lost, Point? place)
    {
        // Not when the window lost it to another one, or the user clicked beside everything.
        if (!_window.IsActive || _window.FocusManager?.GetFocusedElement() is not null || Newest != lost || CanStop(lost))
        {
            return;
        }

        // A dialog fades before it is gone. Only then does the button that opened it work again.
        if (_parents is [.., FAContentDialog dialog] && dialog.IsAttachedToVisualTree() && FindNearest(dialog, default) is null)
        {
            dialog.DetachedFromVisualTree += OnDetached;
            return;

            void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
            {
                dialog.DetachedFromVisualTree -= OnDetached;
                Dispatcher.UIThread.Post(() => Restore(lost, place), DispatcherPriority.Background);
            }
        }

        FindNext(place ?? default)?.Focus(_method);
    }

    private Control? FindNext(Point place)
    {
        foreach (var parent in _parents.Where(parent => parent.IsAttachedToVisualTree() && parent.IsEffectivelyVisible))
        {
            if (FindNearest(parent, place) is { } near)
            {
                return near;
            }
        }

        // The page may be another one now, where the user goes on. Otherwise, back to where they came from.
        var page = _window.GetVisualDescendants().OfType<UserControl>().FirstOrDefault(IsPage);
        var isPageLeft = _parents is [.., var part] && IsPage(part) && !part.IsAttachedToVisualTree();
        return (isPageLeft ? null : _history.Select(TargetOf).OfType<Control>().LastOrDefault(IsGoal))
            ?? (page ?? (Visual)_window).GetVisualDescendants().OfType<Control>().FirstOrDefault(IsGoal);
    }

    private Control? FindNearest(Control parent, Point place) => parent.GetVisualDescendants().OfType<Control>()
        .Where(IsGoal)
        .MinBy(control => control.TranslatePoint(default, _window) is { } other ? Point.Distance(place, other) : double.MaxValue);
}
