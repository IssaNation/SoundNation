using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

internal sealed partial class PlayerBar : UserControl
{
    // Narrower than this, the progress goes under the name.
    private const double NarrowWidth = 840;

    // Narrower than this, there is only room for the name beside the buttons.
    private const double PictureWidth = 620;

    private PlayerBarViewModel? _viewModel;
    private bool? _isNarrow;

    public PlayerBar()
    {
        InitializeComponent();
        Arrange(isNarrow: false);

        // A sound's end disables the button. The keyboard goes on beside it instead of at the window's start.
        PauseButton.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEffectivelyEnabledProperty && !PauseButton.IsEffectivelyEnabled && PauseButton.IsFocused)
            {
                StopAllButton.Focus();
            }
        };
    }

    /// <inheritdoc/>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        Unfollow();
        if (this.IsAttachedToVisualTree())
        {
            Follow();
        }
    }

    // The view model lives as long as the app and the bar only as long as its page is shown.
    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unfollow();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && Bounds.Width > 0)
        {
            Arrange(Bounds.Width < NarrowWidth);
            Art.IsVisible = Bounds.Width >= PictureWidth;
        }
    }

    private void Follow()
    {
        Unfollow();
        _viewModel = DataContext as PlayerBarViewModel;
        if (_viewModel is not null)
        {
            _viewModel.ProgressChanged += ShowProgress;
            ShowProgress();
        }
    }

    private void Unfollow()
    {
        if (_viewModel is not null)
        {
            _viewModel.ProgressChanged -= ShowProgress;
            _viewModel = null;
        }
    }

    private void ShowProgress() => ProgressLine.Show(_viewModel!.Progress);

    // Wide: everything in one row, the note over the line and the time under it. Narrow: two rows, with the
    // line, the note and the time under the name and the buttons.
    private void Arrange(bool isNarrow)
    {
        if (isNarrow == _isNarrow)
        {
            return;
        }

        _isNarrow = isNarrow;
        Card.Classes.Set("Narrow", isNarrow);
        Layout.ColumnDefinitions = new(isNarrow ? "Auto,*,Auto,Auto,Auto,Auto" : "Auto,2*,Auto,5*,Auto,Auto,Auto");
        Layout.RowDefinitions = new(isNarrow ? "Auto,Auto" : "Auto");
        Layout.RowSpacing = isNarrow ? 2 : 0;
        Place(Art, 0, new(0, 0, 14, 0));
        Place(Texts, 1, new(0, 0, 16, 0));
        Place(PauseButton, 2, default);
        Place(StopAllButton, isNarrow ? 3 : 4, new(isNarrow ? 8 : 0, 0, 0, 0));
        Place(Divider, isNarrow ? 4 : 5, new(isNarrow ? 16 : 22, 0));
        Place(Sliders, isNarrow ? 5 : 6, default);
        Place(Middle, isNarrow ? 0 : 3, isNarrow ? default : new(24, 0));
        Grid.SetRow(Middle, isNarrow ? 1 : 0);
        Grid.SetColumnSpan(Middle, isNarrow ? 4 : 1);
        Grid.SetRowSpan(Divider, isNarrow ? 2 : 1);
        Grid.SetRowSpan(Sliders, isNarrow ? 2 : 1);
        Art.Width = Art.Height = isNarrow ? 46 : 58;
        Sliders.Width = isNarrow ? 196 : 264;

        Middle.RowDefinitions = new(isNarrow ? "0,Auto,16" : "34,Auto,34");
        Middle.ColumnDefinitions = new(isNarrow ? "*,Auto" : "*");
        Grid.SetColumnSpan(ProgressLine, isNarrow ? 2 : 1);
        Grid.SetRow(Notes, isNarrow ? 2 : 0);
        Notes.HorizontalAlignment = isNarrow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Notes.Margin = new(0, 0, isNarrow ? 12 : 0, 0);
        NoteText.IsVisible = !isNarrow;
        ShortNoteText.IsVisible = isNarrow;
        Grid.SetRow(TimeText, 2);
        Grid.SetColumn(TimeText, isNarrow ? 1 : 0);
        TimeText.HorizontalAlignment = isNarrow ? HorizontalAlignment.Right : HorizontalAlignment.Center;

        static void Place(Control control, int column, Thickness margin)
        {
            Grid.SetColumn(control, column);
            control.Margin = margin;
        }
    }
}
