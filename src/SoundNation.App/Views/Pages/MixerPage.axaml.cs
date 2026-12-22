using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The mixer: strips beside each other, or rows under each other when there is little room.
/// </summary>
internal sealed partial class MixerPage : UserControl
{
    public static readonly DirectProperty<MixerPage, int> AppColumnsProperty =
        AvaloniaProperty.RegisterDirect<MixerPage, int>(nameof(AppColumns), page => page.AppColumns);

    // The least room for six strips, with their margins.
    private const double StripsWidth = 900;
    private const double StripsHeight = 528;

    // The least room for an app in a row.
    private const double AppWidth = 150;

    private readonly MixerDrag _drag;

    public MixerPage()
    {
        InitializeComponent();
        _drag = new(Host, DragLayer, (app, channel) => Move(app, channel, NavigationMethod.Pointer));
        Host.SizeChanged += (_, e) => Arrange(e.NewSize);
    }

    /// <summary>Gets how many apps are beside each other in a row.</summary>
    public int AppColumns
    {
        get;
        private set => SetAndRaise(AppColumnsProperty, ref field, value);
    } = 1;

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _drag.Cancel();
    }

    private void Arrange(Size size)
    {
        AppColumns = Math.Max(1, (int)(size.Width / AppWidth));
        var layout = (DataTemplate)Resources[size is { Width: >= StripsWidth, Height: >= StripsHeight } ? "StripsLayout" : "RowsLayout"]!;
        if (Host.ContentTemplate != layout)
        {
            _drag.Cancel();
            Host.ContentTemplate = layout;

            // Not before: without a template, the page itself would be shown in it.
            Host.Content = DataContext;
        }
    }

    private void OnAppClick(object? sender, RoutedEventArgs e) => Open((Button)sender!);

    private void OnAppContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        Open((Button)sender!);
        e.Handled = true;
    }

    private void Open(Button button)
    {
        if (button.DataContext is not MixerAppViewModel app)
        {
            return;
        }

        var card = new MixerAppCard { DataContext = app };
        var flyout = new Flyout { Content = card, Placement = PlacementMode.BottomEdgeAlignedLeft };
        card.ChannelChosen += (channel, method) =>
        {
            flyout.Hide();

            // After the flyout has given back the focus.
            Dispatcher.UIThread.Post(() => Move(app, channel, method), DispatcherPriority.Input);
        };
        flyout.ShowAt(button);
    }

    // The focus goes with the app.
    private void Move(MixerAppViewModel app, MixerChannel channel, NavigationMethod method)
    {
        (DataContext as MixerPageViewModel)?.Move(app, channel);
        UpdateLayout();
        Host.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.DataContext == app)?.Focus(method);
    }
}
