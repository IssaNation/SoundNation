using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// Dragging an app into another channel, or on a device, with the mouse or a pen. A finger scrolls instead, and the app's flyout can do
/// the same. It works as dragging a tile of the soundboard does.
/// </summary>
internal sealed class MixerDrag
{
    // Nobody holds the mouse quite still while clicking.
    private const double Threshold = 6;
    private const double GhostOffset = 12;

    private readonly Control _host;
    private readonly Canvas _layer;
    private readonly Control _bar;
    private readonly Action<MixerAppViewModel?, Point> _dragging;
    private readonly Action<MixerAppViewModel, IMixerDropTarget> _drop;
    private Button? _button;
    private MixerAppViewModel? _app;
    private IPointer? _pointer;
    private Point _start;
    private Border? _ghost;
    private IMixerDropTarget? _target;

    /// <param name="host">What has the channels and their apps in it.</param>
    /// <param name="layer">Covers the page, and shows what is dragged. It must not take the pointer.</param>
    /// <param name="bar">Has the devices in it, and covers a part of the channels while it can be seen.</param>
    /// <param name="dragging">Called with the app and the place where the drag begins, and with nothing when it is over.</param>
    /// <param name="drop">Called when an app is let go of over something that takes it.</param>
    public MixerDrag(Control host, Canvas layer, Control bar, Action<MixerAppViewModel?, Point> dragging, Action<MixerAppViewModel, IMixerDropTarget> drop)
    {
        ArgumentNullException.ThrowIfNull(host);

        (_host, _layer, _bar, _dragging, _drop) = (host, layer, bar, dragging, drop);

        // The apps are buttons, which keep these to themselves.
        host.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        host.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        host.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        host.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// Puts the app back.
    /// </summary>
    public void Cancel()
    {
        var pointer = _ghost is null ? null : _pointer;
        _layer.Children.Clear();
        ((_ghost?.Child as Image)?.Source as Bitmap)?.Dispose();
        _button?.Classes.Remove("Dragged");
        _target?.IsDropTarget = false;
        (_button, _app, _pointer, _ghost, _target) = (null, null, null, null, null);
        _dragging(null, default);
        pointer?.Capture(null);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Cancel();
        if (e.Pointer.Type != PointerType.Touch
            && e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed
            && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { DataContext: MixerAppViewModel app } button)
        {
            (_button, _app, _pointer, _start) = (button, app, e.Pointer, e.GetPosition(_layer));
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_app is null || e.Pointer != _pointer)
        {
            return;
        }

        var position = e.GetPosition(_layer);
        if (_ghost is null)
        {
            var way = position - _start;
            if (Math.Abs(way.X) < Threshold && Math.Abs(way.Y) < Threshold)
            {
                return;
            }

            // Now the button knows that this is no click.
            _pointer.Capture(_host);
            _ghost = Copy(_button!);
            _layer.Children.Add(_ghost);
            _button!.Classes.Add("Dragged");
            _dragging(_app, _start);
        }

        Canvas.SetLeft(_ghost, position.X + GhostOffset);
        Canvas.SetTop(_ghost, position.Y + GhostOffset);
        var target = FindTarget(e);
        if (target != _target)
        {
            _target?.IsDropTarget = false;
            _target = target;
            _target?.IsDropTarget = true;
        }

        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (app, target, wasDragging) = (_app, _target, _ghost is not null);
        Cancel();
        e.Handled |= wasDragging;
        if (app is not null && target is not null)
        {
            _drop(app, target);
        }
    }

    // The button loses it to the host when the drag begins.
    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_ghost is not null && e.Source == _host)
        {
            Cancel();
        }
    }

    // What is under the pointer: a device, or else a channel, unless the app is in it.
    private IMixerDropTarget? FindTarget(PointerEventArgs e) => _bar.IsVisible && IsOver(_bar, e)
        ? _bar.GetVisualDescendants().OfType<Border>().FirstOrDefault(device => device.Classes.Contains("DropDevice") && IsOver(device, e))?.DataContext as IMixerDropTarget
        : _host.GetVisualDescendants().OfType<Border>()
            .Where(strip => strip.Classes.Contains("Hue") && IsOver(strip, e))
            .Select(strip => strip.DataContext as MixerStripViewModel)
            .FirstOrDefault(strip => strip is { IsChannel: true } && strip.Channel != _app!.App.Channel);

    private static bool IsOver(Control control, PointerEventArgs e) => new Rect(control.Bounds.Size).Contains(e.GetPosition(control));

    // A picture, because a second button for the same app would only be in the way. Nothing is behind its text while it
    // is drawn, which only plain smoothing can take.
    private static Border Copy(Button button)
    {
        var scaling = TopLevel.GetTopLevel(button)?.RenderScaling ?? 1;
        var picture = new RenderTargetBitmap(PixelSize.FromSize(button.Bounds.Size, scaling), new(96 * scaling, 96 * scaling));
        TextOptions.SetTextRenderingMode(button, TextRenderingMode.Antialias);
        picture.Render(button);
        TextOptions.SetTextRenderingMode(button, TextRenderingMode.Unspecified);
        var image = new Image { Source = picture, Width = button.Bounds.Width, Height = button.Bounds.Height };
        AutomationProperties.SetAccessibilityView(image, AccessibilityView.Raw);
        var card = new Border { Name = "DraggedApp", Child = image };
        card.Classes.Add("Card");
        card.Padding = default;
        return card;
    }
}
