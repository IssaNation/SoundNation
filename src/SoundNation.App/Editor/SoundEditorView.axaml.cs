using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.Core.Library;

namespace SoundNation.App.Editor;

/// <summary>
/// The content of the editor's dialog.
/// </summary>
internal sealed partial class SoundEditorView : UserControl
{
    private static readonly FilePickerFileType PictureFiles = new("Pictures")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp", "*.bmp", "*.ico"],
    };

    private readonly SoundEditorViewModel _viewModel;
    private readonly Action<FAContentDialogResult> _close;

    /// <param name="viewModel">What is edited.</param>
    /// <param name="close">Closes the dialog: secondary to delete the sound.</param>
    public SoundEditorView(SoundEditorViewModel viewModel, Action<FAContentDialogResult> close)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(close);

        _viewModel = viewModel;
        _close = close;
        InitializeComponent();
        AddColors();
        DataContext = viewModel;
        AddHandler(KeyDownEvent, OnEnterDown, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>
    /// Puts the keyboard where the user starts.
    /// </summary>
    public void FocusFirst()
    {
        if (_viewModel.PageIndex == SoundEditorViewModel.PlayingPage)
        {
            HotkeyBox.FocusButton();
            return;
        }

        NameBox.Focus();
        NameBox.SelectAll();
    }

    /// <summary>
    /// Shows why saving did not work.
    /// </summary>
    public void ShowProblem()
    {
        if (_viewModel.Problem is not null)
        {
            ProblemText.BringIntoView();
        }
        else if (_viewModel.EmojiProblem is not null)
        {
            ShowLook();
            EmojiBox.Focus();
            EmojiProblemText.BringIntoView();
        }
        else if (_viewModel.Trim.Problem is not null)
        {
            _viewModel.PageIndex = SoundEditorViewModel.TrimPage;
            TimeFields.Children.OfType<TextBox>().FirstOrDefault(box => box.DataContext is TimeField { IsWrong: true })?.Focus();
            TrimProblemText.BringIntoView();
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // A text field that has the focus has taken it already.
        if (!e.Handled && _viewModel.PageIndex == 0 && e is { Key: Key.V, KeyModifiers: KeyModifiers.Control })
        {
            e.Handled = true;
            _ = PasteAsync();
        }
    }

    // The tab with the picture and what is wrong with it.
    private void ShowLook() => _viewModel.PageIndex = 0;

    private void AddColors()
    {
        ColorList.Items.Add(NewColor("Automatic", "TextFillColorSecondaryBrush", "A"));
        foreach (var name in SoundPalette.Names)
        {
            var words = SoundEditorViewModel.NameOfColor(name);
            ColorList.Items.Add(NewColor(words, $"Sound{words}Brush", null));
        }

        ListBoxItem NewColor(string name, string brushKey, string? letter)
        {
            var item = new ListBoxItem { Tag = letter };
            item.Bind(BackgroundProperty, this.GetResourceObservable(brushKey));
            AutomationProperties.SetName(item, name);
            ToolTip.SetTip(item, name);
            return item;
        }
    }

    // Enter saves, except where it already means something: on buttons and in the list of a combo box.
    private void OnEnterDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None }
            && (e.Source as Control)?.GetSelfAndVisualAncestors().Any(visual => visual is Button or ComboBox or ComboBoxItem) == false)
        {
            e.Handled = true;
            _close(FAContentDialogResult.Primary);
        }
    }

    private void OnTimeLeft(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: TimeField field })
        {
            _viewModel.Trim.Leave(field);
        }
    }

    private void OnDelete(object? sender, RoutedEventArgs e) => _close(FAContentDialogResult.Secondary);

    private void OnRemovePicture(object? sender, RoutedEventArgs e)
    {
        // The button is about to be hidden, which would lose the keyboard's place.
        ChoosePictureButton.Focus();
        _viewModel.RemovePicture();
    }

    private async void OnChoosePicture(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await window.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Choose a picture",
                FileTypeFilter = [PictureFiles, FilePickerFileTypes.All],
            });
        }
        catch (COMException)
        {
            _viewModel.PictureProblem = "Windows could not show its window for choosing files. Try again.";
            return;
        }

        if (files.Count > 0)
        {
            await _viewModel.UsePictureAsync(files[0].OpenReadAsync);
        }
    }

    private void OnPastePicture(object? sender, RoutedEventArgs e) => _ = PasteAsync();

    private Task PasteAsync() =>
        TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? _viewModel.UsePictureAsync(FindAsync(clipboard)) : Task.CompletedTask;

    private static async Task<Func<Task<Stream>>> FindAsync(IClipboard clipboard)
    {
        Func<Task<Stream>>? open;
        try
        {
            using var data = await clipboard.TryGetDataAsync();
            open = data is null ? null : await PictureTransfer.FindAsync(data);
        }
        catch (Exception exception) when (exception is COMException or TimeoutException or InvalidOperationException or ArgumentException or IOException)
        {
            throw new PictureException("The clipboard could not be read. Try again.", exception);
        }

        return open ?? throw new PictureException("There is no picture on the clipboard. Copy one first.");
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects &= DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        ShowLook();
        Func<Task<Stream>>? open;
        try
        {
            open = PictureTransfer.Find(e.DataTransfer);
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException or IOException)
        {
            open = null;
        }

        if (open is null)
        {
            _viewModel.PictureProblem = "No picture arrived. Save it to your PC first, then choose it here.";
            return;
        }

        _ = _viewModel.UsePictureAsync(open);
    }
}
