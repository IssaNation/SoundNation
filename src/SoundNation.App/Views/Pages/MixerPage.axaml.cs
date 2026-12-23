using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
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

    // The least room for the list of profiles between the title and the buttons.
    private const double HeaderWidth = 860;

    // The least room for an app in a row.
    private const double AppWidth = 150;

    private readonly MixerDrag _drag;

    public MixerPage()
    {
        InitializeComponent();
        _drag = new(Host, DragLayer, DeviceBar, OnDragging, OnDrop);
        Host.SizeChanged += (_, e) => Arrange(e.NewSize);
        SizeChanged += (_, e) => ArrangeHeader(e.NewSize.Width < HeaderWidth);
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

    // With little room, the list of profiles is below the title, and Tab goes to it after the buttons.
    private void ArrangeHeader(bool isNarrow)
    {
        Grid.SetRow(ProfilePanel, isNarrow ? 1 : 0);
        Grid.SetColumn(ProfilePanel, isNarrow ? 0 : 1);
        Grid.SetColumnSpan(ProfilePanel, isNarrow ? 4 : 1);
        ProfilePanel.HorizontalAlignment = isNarrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        ProfilePanel.Margin = new(0, isNarrow ? 12 : 0, 0, 0);
        ProfileBox.Width = isNarrow ? double.NaN : 220;
        ProfileBox.TabIndex = isNarrow ? 3 : 0;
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

    private void Open(Button button, bool hasJustChosen = false)
    {
        if (button.DataContext is not MixerAppViewModel app)
        {
            return;
        }

        // To look again ends what the card says about the last choice.
        if (!hasJustChosen)
        {
            app.Look();
        }

        var card = new MixerAppCard { DataContext = app };
        var flyout = new Flyout { Content = card, Placement = PlacementMode.BottomEdgeAlignedLeft };
        card.ChannelChosen += (channel, method) =>
        {
            flyout.Hide();

            // After the flyout has given back the focus.
            Dispatcher.UIThread.Post(() => Move(app, channel, method), DispatcherPriority.Input);
        };
        card.ProfileWanted += () =>
        {
            flyout.Hide();
            Dispatcher.UIThread.Post(app.MakeProfile, DispatcherPriority.Input);
        };
        flyout.ShowAt(button);
    }

    // The devices are shown where the pointer is not, so that nobody drops an app on one by accident.
    private void OnDragging(MixerAppViewModel? app, Point start)
    {
        DeviceBar.VerticalAlignment = start.Y > Bounds.Height / 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        (DataContext as MixerPageViewModel)?.ShowDropDevices(app);
    }

    private void OnDrop(MixerAppViewModel app, IMixerDropTarget target)
    {
        if (target is MixerStripViewModel { Channel: { } channel })
        {
            Move(app, channel, NavigationMethod.Pointer);
        }
        else if (target is MixerDropDevice device)
        {
            // Its card says how that went, and that it stays.
            (DataContext as MixerPageViewModel)?.Send(app, device);
            if (FindButton(app) is { } button)
            {
                Open(button, hasJustChosen: true);
            }
        }
    }

    private Button? FindButton(MixerAppViewModel app) => Host.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.DataContext == app);

    // The focus goes with the app.
    private void Move(MixerAppViewModel app, MixerChannel channel, NavigationMethod method)
    {
        (DataContext as MixerPageViewModel)?.Move(app, channel);
        UpdateLayout();
        FindButton(app)?.Focus(method);
    }
}
