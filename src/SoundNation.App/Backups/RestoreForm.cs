using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.Core.Backups;

namespace SoundNation.App.Backups;

/// <summary>
/// Asks what to restore from a backup, and says what happens then.
/// </summary>
internal sealed class RestoreForm : StackPanel
{
    private const BackupParts Everything = BackupParts.Library | BackupParts.Settings;

    private readonly List<RadioButton> _choices = [];

    public RestoreForm(BackupRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Spacing = 12;
        Children.Add(NewText(row.What.Length == 0 ? row.When : $"{row.When}: {row.What}"));
        if (row.Backup.Parts == Everything)
        {
            var choices = new StackPanel();
            AutomationProperties.SetName(choices, "What to restore");
            foreach (var (text, parts) in new[] { ("Sounds, boards and settings", Everything), ("Only sounds and boards", BackupParts.Library), ("Only settings", BackupParts.Settings) })
            {
                var choice = new RadioButton { Content = text, Tag = parts, IsChecked = parts == Everything };
                choice.IsCheckedChanged += (_, _) => ShowMicrophoneText();
                _choices.Add(choice);
                choices.Children.Add(choice);
            }

            Children.Add(choices);
        }

        Children.Add(NewText("SoundNation closes and starts again for this. What you have now is backed up first, so you can come back to it."));
        Children.Add(MicrophoneText);
        Parts = row.Backup.Parts;
        ShowMicrophoneText();

        void ShowMicrophoneText()
        {
            Parts = _choices.Find(choice => choice.IsChecked == true)?.Tag is BackupParts chosen ? chosen : row.Backup.Parts;
            MicrophoneText.IsVisible = Parts.HasFlag(BackupParts.Settings);
        }
    }

    /// <summary>Gets what the user chose.</summary>
    public BackupParts Parts { get; private set; }

    /// <summary>Gets the sentence that only settings need.</summary>
    internal TextBlock MicrophoneText { get; } = NewText("The microphone is off after that. Turn it on when you are ready.");

    /// <summary>
    /// Makes the dialog around it.
    /// </summary>
    public FAContentDialog CreateDialog() => new()
    {
        Title = "Restore this backup?",
        Content = this,
        PrimaryButtonText = "Restore and start again",
        CloseButtonText = "Cancel",
        DefaultButton = FAContentDialogButton.Close,
    };

    private static TextBlock NewText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
