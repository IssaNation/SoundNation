using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// What is different in Windows because of SoundNation, for a dialog.
/// </summary>
internal sealed partial class MixerChanges : UserControl
{
    // The dialog around this, with its title and its buttons.
    private const double Around = 230;

    private readonly bool _hasVolumes;
    private readonly ObservableCollection<MixerDeviceRow> _devices;
    private readonly Func<string, Task<bool>> _keep;

    /// <param name="rows">The volumes.</param>
    /// <param name="devices">The programs that play on another device.</param>
    /// <param name="keep">Lets a program keep its device, and tells whether that is written down.</param>
    public MixerChanges(IReadOnlyList<MixerChangeRow> rows, IReadOnlyList<MixerDeviceRow> devices, Func<string, Task<bool>> keep)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(devices);

        InitializeComponent();
        (_hasVolumes, _devices, _keep) = (rows.Count > 0, [.. devices], keep);
        ChangeList.ItemsSource = rows;
        DeviceList.ItemsSource = _devices;
        ShowParts();
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // So that only this scrolls, and not the dialog too.
        Scroller.MaxHeight = Math.Clamp((TopLevel.GetTopLevel(this)?.ClientSize.Height ?? 0) - Around, 160, 560);
    }

    private void ShowParts()
    {
        Table.IsVisible = _hasVolumes;
        DevicePart.IsVisible = _devices.Count > 0;
        NoneText.IsVisible = !_hasVolumes && _devices.Count == 0;
    }

    private async void OnKeepClick(object? sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        var row = (MixerDeviceRow)button.DataContext!;
        var isKept = await _keep(row.Program);
        NotKeptText.Text = isKept ? null : Texts.MixerDevice_NotKept.With(row.App);
        NotKeptText.IsVisible = !isKept;
        var place = _devices.IndexOf(row);
        if (!isKept || place < 0)
        {
            // Pressed twice, the second time has nothing left to do.
            return;
        }

        _devices.Remove(row);
        ShowParts();

        // The focus goes to the next one, or on to the button that closes the dialog.
        UpdateLayout();
        var dialog = this.FindAncestorOfType<FAContentDialog>();
        dialog?.IsPrimaryButtonEnabled = _hasVolumes || _devices.Count > 0;
        var buttons = DeviceList.GetVisualDescendants().OfType<Button>().ToList();
        if (buttons.Count > 0)
        {
            buttons[Math.Min(place, buttons.Count - 1)].Focus(NavigationMethod.Tab);
        }
        else
        {
            dialog?.GetVisualDescendants().OfType<Button>().FirstOrDefault(other => other.Name == "CloseButton")?.Focus(NavigationMethod.Tab);
        }
    }
}
