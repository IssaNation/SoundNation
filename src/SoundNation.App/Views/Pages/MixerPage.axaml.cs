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

    // The least room for the output between the title and the buttons, and for the list of profiles beside it.
    private const double OutputWidth = 810;
    private const double HeaderWidth = 1070;

    // The least room for both beside each other below the title.
    private const double BothWidth = 700;

    // The least room for an app in a row.
    private const double AppWidth = 150;

    private readonly MixerDrag _drag;

    public MixerPage()
    {
        InitializeComponent();
        _drag = new(Host, DragLayer, DeviceBar, OnDragging, OnDrop);
        Host.SizeChanged += (_, e) => Arrange(e.NewSize);
        SizeChanged += (_, _) => ArrangeHeader();
        ProfilePanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                ArrangeHeader();
            }
        };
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

    // With little room, the output and the list of profiles are below the title, and Tab goes to them after the buttons.
    private void ArrangeHeader()
    {
        var hasProfiles = ProfilePanel.IsVisible;
        var isNarrow = Bounds.Width < (hasProfiles ? HeaderWidth : OutputWidth);
        var isStacked = isNarrow && hasProfiles && Bounds.Width < BothWidth;
        Grid.SetRow(ChoicePanel, isNarrow ? 1 : 0);
        Grid.SetColumn(ChoicePanel, isNarrow ? 0 : 1);
        Grid.SetColumnSpan(ChoicePanel, isNarrow ? 4 : 1);
        ChoicePanel.Margin = isNarrow ? new(0, 12, 0, 0) : new(12, 0, 0, 0);
        ChoicePanel.RowDefinitions = new(isStacked ? "Auto,Auto" : "Auto");
        ChoicePanel.ColumnDefinitions = new(!isNarrow ? "*,Auto" : isStacked || !hasProfiles ? "*" : "*,*");
        Grid.SetRow(ProfilePanel, isStacked ? 1 : 0);
        Grid.SetColumn(ProfilePanel, isStacked ? 0 : 1);
        OutputPanel.HorizontalAlignment = isNarrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        OutputBox.Width = isNarrow ? double.NaN : 280;
        ProfileBox.Width = isNarrow ? double.NaN : 180;
        foreach (var control in new Control[] { OutputBox, GoBackButton, OutputSettingsButton, ProfileBox })
        {
            control.TabIndex = isNarrow ? 3 : 0;
        }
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
