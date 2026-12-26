using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Setup;
using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// Asks for the name of something that needs one of its own: a preset or a profile.
/// </summary>
internal static class NameDialog
{
    /// <summary>The most characters in such a name.</summary>
    public const int MaxLength = 40;

    /// <summary>
    /// Shows the dialog. A name that is empty or taken cannot be saved.
    /// </summary>
    /// <param name="dialogs">Shows it.</param>
    /// <param name="title">Its title.</param>
    /// <param name="name">The name to begin with.</param>
    /// <param name="isTaken">Tells whether something else has a name.</param>
    /// <param name="takenText">What to say then.</param>
    /// <param name="maxLength">The most characters in the name.</param>
    /// <returns>The name, or <see langword="null"/> if the user does not want to give one.</returns>
    public static async Task<string?> AskAsync(IDialogs dialogs, string title, string? name, Func<string, bool> isTaken, string takenText, int maxLength = MaxLength)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(isTaken);

        var box = new TextBox { Text = name, PlaceholderText = Texts.Common_Name, MaxLength = maxLength };
        AutomationProperties.SetName(box, Texts.Common_Name);
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap };
        LiveText.SetIsOn(problem, true);
        LiveText.SetFollowsTyping(problem, true);
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new StackPanel { Spacing = 8, Children = { box, problem } },
            PrimaryButtonText = Texts.Common_Save,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        DeviceNameDialog.TakeName(dialog, box);
        box.TextChanged += (_, _) => Check();
        Check();
        return await dialogs.ShowAsync(dialog) == FAContentDialogResult.Primary && Check() ? Name() : null;

        string Name() => box.Text?.Trim() ?? "";

        bool Check()
        {
            var hasOther = isTaken(Name());
            problem.Text = hasOther ? takenText : null;
            problem.IsVisible = hasOther;
            return dialog.IsPrimaryButtonEnabled = Name().Length > 0 && !hasOther;
        }
    }
}
